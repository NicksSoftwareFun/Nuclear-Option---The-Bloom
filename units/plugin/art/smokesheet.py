# makes plugin/art/smoke.png: sixteen soft puffs for the smoke behind Bloom missiles
import numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter as G
rng=np.random.default_rng(11); C=128
yy,xx=np.mgrid[0:C,0:C]/(C-1)*2-1
def noise(s): n=G(rng.standard_normal(xx.shape),s); return n/n.std()
out=np.zeros((C*4,C*4,4))
for i in range(16):
    f=np.zeros_like(xx)
    # a few soft lobes that overlap, eaten at the edge by noise
    for _ in range(rng.integers(4,7)):
        a=rng.uniform(0,6.28); d=rng.uniform(0,.38); r=rng.uniform(.3,.5)
        f=f+np.exp(-((xx-d*np.cos(a))**2+(yy-d*np.sin(a))**2)/(r*r*.55))
    f/=f.max(); e=.15*noise(12)+.07*noise(5)+.02*noise(2.5)
    m=np.clip((f+e-.12)/.75,0,1); m=m*m*(3-2*m)*np.clip((1-np.hypot(xx,yy))*3.2,0,1)
    v=np.clip(.8+.1*noise(9)+.05*noise(4)-.16*yy,.45,1); r,c=divmod(i,4); out[r*C:r*C+C,c*C:c*C+C]=np.dstack([v,v,v,m])
Image.fromarray((np.clip(out,0,1)*255).astype('uint8')).save('smoke.png')
