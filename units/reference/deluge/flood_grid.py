import numpy as np
z=np.load('/home/user/nuclear-option---the-bloom/units/reference/deluge/inverno_valley_terrain_crop.npz');print({k:z[k].shape for k in z})
t=z['ground'];S=10;x0,z0=-45000,-12000;nx,nz=2501,3001
g=np.full((nz,nx),-1e9,np.float32)
for a,b,c in t:
    lo=np.ceil((np.minimum(np.minimum(a,b),c)[[0,2]]-(x0,z0))/S).astype(int);hi=np.floor((np.maximum(np.maximum(a,b),c)[[0,2]]-(x0,z0))/S).astype(int)
    lo=np.maximum(lo,0);hi=np.minimum(hi,(nx-1,nz-1))
    if (hi<lo).any():continue
    X,Z=np.meshgrid(np.arange(lo[0],hi[0]+1),np.arange(lo[1],hi[1]+1));px=X*S+x0;pz=Z*S+z0
    d=(b[2]-c[2])*(a[0]-c[0])+(c[0]-b[0])*(a[2]-c[2])
    if abs(d)<1e-6:continue
    u=((b[2]-c[2])*(px-c[0])+(c[0]-b[0])*(pz-c[2]))/d;v=((c[2]-a[2])*(px-c[0])+(a[0]-c[0])*(pz-c[2]))/d;w=1-u-v
    m=(u>=-1e-4)&(v>=-1e-4)&(w>=-1e-4);h=u*a[1]+v*b[1]+w*c[1]
    s=g[lo[1]:hi[1]+1,lo[0]:hi[0]+1];s[m]=np.maximum(s[m],h[m])
np.save('/tmp/fl/g.npy',g);print((g<-1e8).mean())
