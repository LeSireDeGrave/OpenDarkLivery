"""Compare the PE metadata, IL and resources independently of the debug path."""
from pathlib import Path
import hashlib, json, struct, sys

def payload(path):
    data=path.read_bytes()
    def read(fmt,pos):return struct.unpack_from('<'+fmt,data,pos)
    pe=read('I',0x3c)[0]
    assert data[pe:pe+4]==b'PE\0\0'
    count=read('H',pe+6)[0]
    optional=pe+24
    optsize=read('H',pe+20)[0]
    magic=read('H',optional)[0]
    directories=optional+{0x10b:96,0x20b:112}[magic]
    table=optional+optsize
    sections=[read('IIII',table+40*i+8) for i in range(count)]
    def offset(rva):
        for size,start,raw_size,raw in sections:
            if start<=rva<start+min(size,raw_size):return raw+rva-start
        raise ValueError(f'RVA non mappée {rva}')
    cli=offset(read('I',directories+14*8)[0])
    md,size=read('II',cli+8)
    resources,res_size=read('II',cli+24)
    start=offset(md)
    version_size=read('I',start+12)[0]
    n=read('H',start+16+version_size+2)[0]
    cursor=start+16+version_size+4
    meta=bytearray(data[start:start+size])
    for i in range(n):
        pos,length=read('II',cursor)
        zero=data.index(0,cursor+8)
        name=data[cursor+8:zero]
        if name==b'#GUID':
            assert length==16
            meta[pos:pos+length]=bytes(length)
        cursor=(zero+4)&~3
    # In a managed-only C# assembly the method section follows the fixed-size CLR header.
    assert read('I',cli)[0]==72 and read('I',cli+16)[0]&1 and start>cli+72
    return dict(metadata=bytes(meta),methodSection=data[cli+72:start],
        embeddedResources=data[offset(resources):offset(resources)+res_size] if resources else b'')

def main():
    old,new=(Path(p) for p in sys.argv[1:3])
    a,b=payload(old),payload(new)
    assert a==b,[k for k in a if a[k]!=b[k]]
    sha=lambda d:hashlib.sha256(d).hexdigest()
    result=dict(installed=sha(old.read_bytes()),reconstructed=sha(new.read_bytes()),
                compared={k:sha(v) for k,v in a.items()})
    print(json.dumps(result,indent=2))

if __name__=='__main__':main()
