"""Écriture conservatrice de la couleur, sans changement de format ni d'alpha."""
import io,struct
import numpy as np
from PIL import Image

def export(profile,folder,image,base):
    raw=(folder/profile['texture']).read_bytes()
    size=profile['size']
    if profile['export']=='BGRA8':
        pixels=np.frombuffer(raw[128:],np.uint8).reshape(size,size,4).copy()
        pixels[:,:,:3]=image[:,:,[2,1,0]]
        return raw[:128]+pixels.tobytes()
    if profile['export']!='BC3' or raw[84:88]!=b'DXT5':raise ValueError('Format DDS incompatible')
    count=struct.unpack_from('<I',raw,28)[0]
    offset=128;result=bytearray(raw)
    rgb=Image.fromarray(image[:,:,:3]);original=Image.fromarray(base[:,:,:3])
    for level in range(count):
        n=size>>level
        if n<4 or n%4:raise ValueError('Dimensions du niveau BC3 non prises en charge')
        candidate=rgb.resize((n,n),Image.Resampling.BOX)
        before=original.resize((n,n),Image.Resampling.BOX)
        changed=(np.asarray(candidate)!=np.asarray(before)).any(2)
        buf=io.BytesIO();candidate.convert('RGBA').save(buf,'DDS',pixel_format='DXT5')
        packed=np.frombuffer(buf.getvalue()[128:],np.uint8).reshape(n//4,n//4,16)
        length=n*n
        out=np.frombuffer(result,np.uint8,count=length,offset=offset).reshape(packed.shape)
        flags=changed.reshape(n//4,4,n//4,4).transpose(0,2,1,3).reshape(n//4,n//4,16)
        safe=flags.all(2)
        out[:,:,8:][safe]=packed[:,:,8:][safe]
        # Sur la frontière, la palette reste celle du bloc natif. Seuls les
        # sélecteurs couleur des texels peints peuvent changer.
        yy,xx=np.where(flags.any(2)&~safe)
        if len(yy):
            blocks=out[yy,xx].copy()
            ends=blocks[:,8:12].copy().view('<u2').astype(np.int32)
            r,g,b=ends>>11,(ends>>5)&63,ends&31
            colors=np.stack(((r<<3)|(r>>2),(g<<2)|(g>>4),(b<<3)|(b>>2)),axis=-1)
            p,q=colors[:,0],colors[:,1]
            palette=np.stack((p,q,(2*p+q)//3,(p+2*q)//3),axis=1)
            wanted=np.asarray(candidate).reshape(n//4,4,n//4,4,3).transpose(0,2,1,3,4)[yy,xx].reshape(-1,16,3)
            distance=((wanted[:,:,None,:]-palette[:,None,:,:])**2).sum(3)
            shift=(2*np.arange(16,dtype=np.uint32))[None,:]
            old=(blocks[:,12:].copy().view('<u4')>>shift)&3
            pick=np.where(flags[yy,xx],np.argmin(distance,axis=2),old).astype(np.uint32)
            selectors=np.bitwise_or.reduce(pick<<shift,axis=1).astype('<u4')
            out[yy,xx,12:]=selectors.view(np.uint8).reshape(-1,4)
        offset+=length
    if offset!=len(raw):raise ValueError('Longueur de chaîne mip inattendue')
    return bytes(result)

