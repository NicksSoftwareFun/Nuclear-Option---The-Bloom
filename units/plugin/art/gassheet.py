# makes plugin/art/gas.png: sixteen soft wide puffs for the nerve gas
import numpy as np, sys
from PIL import Image
from scipy.ndimage import gaussian_filter, zoom
rng=np.random.default_rng(7); N=256
def noise(n,octs,seed):
    r=np.random.default_rng(seed); out=np.zeros((n,n)); amp=1
    for o in range(octs):
        k=4*2**o; g=r.random((k+3,k+3)); z=zoom(g,(n/k),order=3)[:n,:n]; out+=amp*(z-.5); amp*=.55
    return out
sheet=np.zeros((4*N,4*N,4),np.float32)
yy,xx=np.mgrid[0:N,0:N]/(N-1)*2-1
for t in range(16):
    r=np.random.default_rng(100+t)
    h=np.zeros((N,N))
    # soft balls that melt into each other, and fine wisps over them
    for b in range(22):
        ang=r.random()*6.283; d=r.random()**.5*.5; rad=r.uniform(.25,.5)
        cx,cy=np.cos(ang)*d,np.sin(ang)*d
        h+=np.exp(-((xx-cx)**2+(yy-cy)**2)/(rad*rad*.45))*r.uniform(.5,1)
    h/=np.percentile(h,97)
    n=noise(N,6,500+t); n=(n-n.mean())/n.std()
    R=np.sqrt(xx**2+yy**2)
    edge=np.clip((.97-R)/.6,0,1); edge=edge*edge*(3-2*edge)
    a=np.clip(h*1.15+n*.16-.12,0,1)*edge
    a=gaussian_filter(a,1.2)
    hh=gaussian_filter(h*.5+n*.05,3)
    gy,gx=np.gradient(hh); gy*=N/2; gx*=N/2
    light=np.clip(.62+gx*.10+gy*.22,0,1)
    v=.6+.4*gaussian_filter(light,1.5)
    r0,c0=divmod(t,4)
    s=sheet[r0*N:(r0+1)*N,c0*N:(c0+1)*N]; s[...,:3]=v[...,None]; s[...,3]=a
Image.fromarray((np.clip(sheet,0,1)*255).astype('uint8'),'RGBA').resize((1024,1024)).save(sys.argv[1])
a=sheet[...,3]; print('cover',(a>.3).mean(),a.mean())
