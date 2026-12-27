import numpy as np, json
from PIL import Image, ImageDraw
g=np.load('/tmp/fl/g.npy');S=10
xs=np.arange(g.shape[1])*S-45000;zs=np.arange(g.shape[0])*S-12000;X,Z=np.meshgrid(xs,zs)
L=[(0,200,0.01,.01),(100,5400,7055.7,600),(200,9500,7055.7,600),(300,11500,7055.7,600),(400,15000,7055.7,600),(500,17600,7055.7,600),(600,19200,7055.7,600)]
f=np.array([-.5569,.8305]);r=np.array([.8305,.5569])
s=(X+23132.7)*f[0]+(Z+6857.9)*f[1];w=(X+23132.7)*r[0]+(Z+6857.9)*r[1]
top=175.9-.0061*s   # top face always local y0 (pos -300, half height 300) after 100 s; before: -300+sy/2
t2=np.full(g.shape,1e9,np.float32);t10=t2.copy()
for t in range(2,601,2):
    i=min(int(t//100),5);k=(t-L[i][0])/100;l,wd,h=[L[i][j]*(1-k)+L[i+1][j]*k for j in(1,2,3)]
    ty=top-300+h/2
    ins=(s>0)&(s<l)&(abs(w)<wd/2);d=ty-g
    t2[ins&(d>2)&(t2>1e8)]=t;t10[ins&(d>10)&(t10>1e8)]=t
np.savez_compressed('/tmp/fl/f.npz',t2=t2,t10=t10,top=top.astype(np.float32))
if __name__=='__main__':
    x0,x1,z0,z1=-32000,-22000,-9500,5000
    c=(slice((z0+12000)//S,(z1+12000)//S),slice((x0+45000)//S,(x1+45000)//S))
    h=g[c];gy,gx=np.gradient(h,S);sh=np.clip(.6+.5*(gx-gy),.2,1)
    im=np.stack([sh*170]*3,-1);T=t10[c];m=T<1e8
    col=np.stack([255*np.clip(T/300,0,1),120+0*T,255*(1-np.clip(T/300,0,1))],-1);im[m]=im[m]*.4+col[m]*.6
    im=Image.fromarray(im[::-1].astype(np.uint8));d=ImageDraw.Draw(im)
    q=lambda x,z:((x-x0)/S,(z1-z)/S)
    for x in range(x0,x1,1000): d.line([q(x,z0),q(x,z1)],fill=(90,90,90)); d.text(q(x,z1),str(x))
    for z in range(z0+500,z1,1000): d.line([q(x0,z),q(x1,z)],fill=(90,90,90)); d.text(q(x0,z),str(z))
    d.ellipse([a+b for a,b in zip(q(-24205,-7290)*2,(-6,-6,6,6))],fill=(255,0,0))
    im.save('/tmp/fl/map.png')
