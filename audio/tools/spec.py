import sys,glob,os,numpy as np,soundfile as sf
import matplotlib; matplotlib.use('Agg'); import matplotlib.pyplot as plt
files=sorted(glob.glob(sys.argv[1]+'/*.wav')); 
if len(sys.argv)>3: files=[f for f in files if any(os.path.basename(f).startswith(p) for p in sys.argv[3:])]
n=len(files); cols=4; rows=(n+cols-1)//cols
fig,ax=plt.subplots(rows,cols,figsize=(cols*4,rows*2.2))
ax=np.array(ax).reshape(-1)
for a,f in zip(ax,files):
    x,sr=sf.read(f); P,fr,tt,im=a.specgram(x,NFFT=1024,Fs=sr,noverlap=768,cmap='magma'); mx=10*np.log10(P.max()); im.set_clim(mx-65,mx); a.set_ylim(0,9000)
    a.set_title(f'{os.path.basename(f)} {len(x)/sr:.2f}s rms{20*np.log10(np.sqrt(np.mean(x**2))+1e-9):.0f}',fontsize=8); a.tick_params(labelsize=6)
for a in ax[n:]: a.axis('off')
plt.tight_layout(); plt.savefig(sys.argv[2],dpi=70)
