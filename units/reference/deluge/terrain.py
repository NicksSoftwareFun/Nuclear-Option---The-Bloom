"""Height queries over build_terrain.py output. T=Terrain(path); T.h(x,z) ground height, T.slope(x,z) degrees, T.solid(x,z) top of building/bridge or None."""
import numpy as np
class _Grid:
    def __init__(s,t,c):
        e=t[:,:,[0,2]]; big=(e.max(1)-e.min(1)).max(1)>6*c; s.big=t[big].astype(float); t=t[~big]
        s.t=t; s.c=c; lo=np.floor(t[:,:,[0,2]].min(1)/c).astype(int); hi=np.floor(t[:,:,[0,2]].max(1)/c).astype(int)
        I=np.arange(len(t)); ks=[];vs=[]; n=(hi-lo).max(0)
        for a in range(n[0]+1):
            for b in range(n[1]+1):
                m=(lo[:,0]+a<=hi[:,0])&(lo[:,1]+b<=hi[:,1])
                if m.any(): ks.append((lo[m,0]+a+5000)*10000+lo[m,1]+b+5000); vs.append(I[m])
        k=np.concatenate(ks); v=np.concatenate(vs); o=np.argsort(k,kind='stable'); s.k=k[o]; s.v=v[o]
    def hit(s,x,z,best=max):
        k=(int(np.floor(x/s.c))+5000)*10000+int(np.floor(z/s.c))+5000; a,b=np.searchsorted(s.k,[k,k+1])
        if a==b and not len(s.big): return None
        T=np.concatenate([s.t[s.v[a:b]].astype(float),s.big]); A,B,C=T[:,0],T[:,1],T[:,2]
        d=(B[:,2]-C[:,2])*(A[:,0]-C[:,0])+(C[:,0]-B[:,0])*(A[:,2]-C[:,2]); ok=abs(d)>1e-9; d=np.where(ok,d,1)
        u=((B[:,2]-C[:,2])*(x-C[:,0])+(C[:,0]-B[:,0])*(z-C[:,2]))/d; v=((C[:,2]-A[:,2])*(x-C[:,0])+(A[:,0]-C[:,0])*(z-C[:,2]))/d; w=1-u-v
        m=ok&(u>=-1e-5)&(v>=-1e-5)&(w>=-1e-5)
        if not m.any(): return None
        y=u*A[:,1]+v*B[:,1]+w*C[:,1]; return float(best(y[m]))
class Terrain:
    def __init__(s,p):
        d=np.load(p); s.g=_Grid(d['ground'],100.); s.o=_Grid(d['solid'],50.)
    def h(s,x,z): return s.g.hit(x,z)
    def solid(s,x,z): return s.o.hit(x,z)
    def normal(s,x,z,r=6.):
        a,b,c,d=s.h(x+r,z),s.h(x-r,z),s.h(x,z+r),s.h(x,z-r)
        if None in(a,b,c,d): return None
        n=np.array([(b-a)/(2*r),1.,(d-c)/(2*r)]); return n/np.linalg.norm(n)
    def slope(s,x,z,r=6.):
        n=s.normal(x,z,r); return 90. if n is None else float(np.degrees(np.arccos(n[1])))
