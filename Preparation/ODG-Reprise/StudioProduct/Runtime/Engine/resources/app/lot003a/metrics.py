import ctypes as C
from ctypes import wintypes as W
import threading
import time
import numpy as np


def stats(values):
    return dict(n=len(values),mediane=float(np.median(values)),p95=float(np.percentile(values,95)),brut=values)


def timed(fn):
    start=time.perf_counter_ns()
    cpu=time.process_time_ns()
    value=fn()
    return value,(time.perf_counter_ns()-start)/1e6,(time.process_time_ns()-cpu)/1e6


class Memory(C.Structure):
    _fields_=[('size',W.DWORD),('faults',W.DWORD)]+[(s,C.c_size_t) for s in ('peak','current','a','b','c','d','e','f')]


def ram():
    m=Memory()
    if not C.windll.psapi.GetProcessMemoryInfo(C.c_void_p(-1),C.byref(m),C.sizeof(m)):
        raise C.WinError()
    return {'resident_octets':m.current,'pic_processus_octets':m.peak}


class GpuSamples:
    """NVML board-wide observations, including desktop activity."""
    def __init__(self):
        self.rows=[]
        self.stop=threading.Event()
        try:
            self.lib=C.WinDLL('nvml.dll')
            self.dev=C.c_void_p()
            if self.lib.nvmlInit_v2() or self.lib.nvmlDeviceGetHandleByIndex_v2(0,C.byref(self.dev)):
                raise OSError('NVML init')
        except OSError:
            self.lib=None
        self.thread=threading.Thread(target=self.sample,daemon=True)

    def sample(self):
        while self.lib:
            util=(C.c_uint*2)()
            mem=(C.c_uint64*3)()
            watts=C.c_uint()
            if not (self.lib.nvmlDeviceGetUtilizationRates(self.dev,C.byref(util)) or
                    self.lib.nvmlDeviceGetMemoryInfo(self.dev,C.byref(mem)) or
                    self.lib.nvmlDeviceGetPowerUsage(self.dev,C.byref(watts))):
                self.rows.append([util[0],mem[2],watts.value/1000])
            if self.stop.wait(.05): break

    def __enter__(self):
        self.thread.start()
        return self

    def __exit__(self,*args):
        self.stop.set()
        self.thread.join()
        if self.lib: self.lib.nvmlShutdown()

    def result(self):
        return {key:stats(list(values)) for key,values in zip(('gpu_pct_carte','vram_carte_octets','watts_carte'),zip(*self.rows))}

