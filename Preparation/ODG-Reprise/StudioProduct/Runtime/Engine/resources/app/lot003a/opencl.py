"""Minimal OpenCL 1.2 host binding. All timings in kernel_ms are device events."""
import ctypes as C
from pathlib import Path
import numpy as np

P=C.c_void_p
I=C.c_int
U=C.c_uint
S=C.c_size_t
L=C.c_uint64


class Device:
    def __init__(self):
        self.api=C.WinDLL('OpenCL.dll')
        def bind(name,result,*args):
            f=getattr(self.api,'cl'+name)
            f.argtypes=args
            f.restype=result
            setattr(self,name,f)
        bind('GetPlatformIDs',I,U,C.POINTER(P),C.POINTER(U))
        bind('GetDeviceIDs',I,P,L,U,C.POINTER(P),C.POINTER(U))
        bind('GetDeviceInfo',I,P,U,S,P,P)
        bind('CreateContext',P,P,U,C.POINTER(P),P,P,C.POINTER(I))
        bind('CreateCommandQueue',P,P,P,L,C.POINTER(I))
        bind('CreateProgramWithSource',P,P,U,C.POINTER(C.c_char_p),C.POINTER(S),C.POINTER(I))
        bind('BuildProgram',I,P,U,C.POINTER(P),C.c_char_p,P,P)
        bind('GetProgramBuildInfo',I,P,P,U,S,P,P)
        bind('CreateKernel',P,P,C.c_char_p,C.POINTER(I))
        bind('CreateBuffer',P,P,L,S,P,C.POINTER(I))
        bind('SetKernelArg',I,P,U,S,P)
        bind('EnqueueNDRangeKernel',I,P,P,U,P,C.POINTER(S),P,U,P,C.POINTER(P))
        for name in ('Read','Write'):
            bind('Enqueue'+name+'Buffer',I,P,P,U,S,S,P,U,P,P)
        bind('WaitForEvents',I,U,C.POINTER(P))
        bind('GetEventProfilingInfo',I,P,U,S,P,P)
        for obj in ('MemObject','Event','Kernel','Program','CommandQueue','Context'):
            bind('Release'+obj,I,P)
        count=U()
        self.check(self.GetPlatformIDs(0,None,C.byref(count)))
        platforms=(P*count.value)()
        self.check(self.GetPlatformIDs(count,platforms,None))
        devices=[]
        for platform in platforms:
            ds=(P*16)()
            if self.GetDeviceIDs(platform,4,16,ds,C.byref(count))==0:
                for d in ds[:count.value]:
                    name=C.create_string_buffer(256)
                    self.check(self.GetDeviceInfo(d,0x102b,256,name,None))
                    devices.append((name.value.decode(),d))
        if not devices:
            raise RuntimeError('Aucun GPU OpenCL')
        self.name,d=next((v for v in devices if '5070' in v[0]),devices[0])
        dev=P(d)
        err=I()
        self.ctx=self.CreateContext(None,1,C.byref(dev),None,None,C.byref(err))
        self.check(err.value)
        self.queue=self.CreateCommandQueue(self.ctx,d,2,C.byref(err))
        self.check(err.value)
        src=C.c_char_p(Path(__file__).with_name('projection.cl').read_bytes())
        self.program=self.CreateProgramWithSource(self.ctx,1,C.byref(src),None,C.byref(err))
        self.check(err.value)
        code=self.BuildProgram(self.program,1,C.byref(dev),b'-cl-std=CL1.2',None,None)
        if code:
            log=C.create_string_buffer(65536)
            self.GetProgramBuildInfo(self.program,d,0x1183,len(log),log,None)
            raise RuntimeError(log.value.decode())
        self.kernels={}
        for name in ('prepare','render'):
            self.kernels[name]=self.CreateKernel(self.program,name.encode(),C.byref(err))
            self.check(err.value)
        self.buffers=[]
        self.bytes=0

    @staticmethod
    def check(code):
        if code: raise RuntimeError(f'OpenCL {code}')

    def buffer(self,array,copy=True):
        err=I()
        size=max(1,array.nbytes)
        mem=self.CreateBuffer(self.ctx,33 if copy and array.nbytes else 1,size,
                              array.ctypes.data if copy and array.nbytes else None,C.byref(err))
        self.check(err.value)
        self.buffers.append(mem)
        self.bytes+=size
        return P(mem)

    def transfer(self,mem,a,write=False):
        if a.nbytes:
            f=self.EnqueueWriteBuffer if write else self.EnqueueReadBuffer
            self.check(f(self.queue,mem,1,0,a.nbytes,a.ctypes.data,0,None,None))

    def run(self,name,items,*args):
        if not items: return 0.
        kernel=self.kernels[name]
        for i,arg in enumerate(args):
            obj=arg if isinstance(arg,P) else I(arg)
            self.check(self.SetKernelArg(kernel,i,C.sizeof(obj),C.byref(obj)))
        event=P()
        self.check(self.EnqueueNDRangeKernel(self.queue,kernel,1,None,C.byref(S(items)),None,0,None,C.byref(event)))
        self.check(self.WaitForEvents(1,C.byref(event)))
        times=[]
        for key in (0x1282,0x1283):
            t=L()
            self.check(self.GetEventProfilingInfo(event,key,8,C.byref(t),None))
            times.append(t.value)
        self.ReleaseEvent(event)
        return (times[1]-times[0])/1e6

    def clear(self):
        for mem in self.buffers: self.ReleaseMemObject(mem)
        self.buffers.clear()
        self.bytes=0

    def close(self):
        self.clear()
        for kernel in self.kernels.values(): self.ReleaseKernel(kernel)
        self.ReleaseProgram(self.program)
        self.ReleaseCommandQueue(self.queue)
        self.ReleaseContext(self.ctx)

