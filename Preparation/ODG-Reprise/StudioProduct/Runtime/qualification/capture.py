"""Photographier seulement le client visible de la candidate de qualification."""
import sys,ctypes as c,time
from ctypes import wintypes as w
from PIL import ImageGrab
u=c.windll.user32
u.SetThreadDpiAwarenessContext(c.c_void_p(-4))
h=w.HWND(int(sys.argv[1]))
u.GetWindow.restype=w.HWND
def visible():
    p=w.POINT()
    r=w.RECT()
    if not u.GetClientRect(h,c.byref(r)) or not u.ClientToScreen(h,c.byref(p)):return
    bounds=(p.x,p.y,p.x+r.right,p.y+r.bottom)
    if not u.IsWindowVisible(h) or u.IsIconic(h) or r.right<440:return
    top=h
    while top:
        hidden=w.DWORD()
        if u.IsWindowVisible(top) and not u.IsIconic(top):
            if c.windll.dwmapi.DwmGetWindowAttribute(top,14,c.byref(hidden),4)!=0:return
            if top.value==h.value:return bounds if not hidden.value else None
            rect=w.RECT()
            if not hidden.value and u.GetWindowRect(top,c.byref(rect)) and rect.right>bounds[0] and rect.bottom>bounds[1] and rect.left<bounds[2] and rect.top<bounds[3]:return
        handle=u.GetWindow(top,3) # GW_HWNDPREV
        if not handle:return
        top=w.HWND(handle)
for _ in range(10):
    start=visible()
    if start:
        shot=ImageGrab.grab(start,all_screens=True)
        if start==visible():
            shot.save(sys.argv[2])
            break
    time.sleep(.15)
else:sys.exit("Fenêtre de recette masquée")
