"""Bake original vehicle flipbooks, fracture cards, and Unity import settings. No source artwork."""
from pathlib import Path
import math
import uuid
import re
import numpy as np
from PIL import Image, ImageDraw
from scipy.ndimage import map_coordinates, gaussian_filter

root = Path(__file__).resolve().parents[2]
fx = root / 'Assets/Resources/Fx'
n = 128
y, x = np.mgrid[0:n,0:n] / (n - 1) * 2 - 1
def uid(s):
    return uuid.uuid5(uuid.NAMESPACE_URL, 'racingproject:vehicle-art-v1:' + s).hex
def sat(a):
    return np.clip(a,0,1)
def rgba(rgb, a):
    if np.ndim(rgb) == 2: rgb = np.broadcast_to(rgb[:,:,None], (n,n,3))
    return Image.fromarray((sat(np.dstack((rgb,a))) * 255 + .5).astype('uint8'), 'RGBA')
def smooth(a):
    a=sat(a); return a*a*(3-2*a)
def noise(seed, x, y, z):
    # A periodic 3D field sampled on a gently advected slice; frames share the same billows.
    rng=np.random.default_rng(seed)
    field=rng.random((16,16,16))
    xyz=np.broadcast_arrays(z,y,x)
    return map_coordinates(field, np.stack(xyz), order=1, mode='grid-wrap',prefilter=False)
def volume(row,f):
    age=f/3
    a=x.copy(); b=y.copy()
    # Coherent twist changes in time rather than changing the noise seed every frame.
    ang=(.33-.014*row)*np.exp(-2.2*(a*a+b*b))*(.4+age)
    u=a*np.cos(ang)-b*np.sin(ang); v=b*np.cos(ang)+a*np.sin(ang)
    broad=noise(102+row,3.8*u+5,3.8*v+9,4+age*.64)
    fine=noise(501+row,9*u+3,9*v+2,1+age*.8)
    fine2=noise(901+row,24*u,24*v,5+age*.95)
    u += (broad-.5)*.24; v += (fine-.5)*.105
    seed=np.random.default_rng(433+row)
    lobes=np.zeros_like(u)
    cnt=[10,13,9,16][row]
    for j in range(cnt):
        theta=2*np.pi*j/cnt + seed.uniform(-.35,.35)
        rr=seed.uniform(.08,.47)
        cx=rr*np.cos(theta); cy=rr*np.sin(theta)-age*.085
        rx=seed.uniform(.19,.40); ry=seed.uniform(.18,.36)
        if row==1: cx*=1.25; cy*=.66; rx*=1.12; ry*=.75
        if row==2: cx*=.72; cy+=.09*np.sin(j); ry*=1.12
        if row==3: cy*=.67; cx*=1.12; rx*=.8; ry*=.68
        r=((u-cx)/rx)**2+((v-cy)/ry)**2
        lobes += np.exp(-r*(1.9-age*.38))*seed.uniform(.46,.79)
    ridge=(broad*.56+fine*.30+fine2*.14)
    d=sat((1-np.exp(-lobes*.88))*(.64+ridge*.8))
    # Advected separations in steam and spray, unlike the soot and clumped soil.
    if row==2: d*=.20+.80*smooth((ridge+.16*np.sin(14*v+3*broad)-.34)*3.2)
    if row==3: d*=.12+.88*smooth((ridge+.13*np.sin(17*u+8*v)-.38)*3.5)
    pad=smooth((.95-np.maximum(np.abs(x),np.abs(y)))*9)
    gy,gx=np.gradient(gaussian_filter(d,1.35))
    light=sat(.49+(-gx*.9-gy)*8+d*.19+ridge*.22)
    if row==3: light=sat(light+.09)
    return rgba(light,d*pad)
def detail(row,f):
    t=f/3; rng=np.random.default_rng(902+row)
    u=x;v=y
    if row in (0,1):
        # Hot jet barrel seen edge-on; detached flame licks flare and then peel off.
        h=(1-v)*.5
        bend=(.055 if row==0 else .19)*np.sin(8*h+2*t)*(1-h)
        w=(.14 if row==0 else .29)*np.sin(np.pi*sat(h))**.58 + .018
        taper=smooth((.91-np.abs(v))*7)
        field=noise(941+row,u*6,v*4,2+t*.9)
        dist=np.abs((u-bend+(field-.5)*.12)/w)
        rim=np.exp(-dist**2*1.65)
        diamonds=.74+.25*np.sin(23*h+2*t)**2
        core=np.exp(-dist**2*7)*(1-.45*h)
        alpha=rim*taper*(.65+.35*field)
        if row==0: rgb=np.stack([.20+.75*core,.48+.50*core,.95+0*core],2)*diamonds[:,:,None]
        else: rgb=np.stack([.98+0*core,.22+.65*core,.042+.25*core**2],2)
        return rgba(rgb,alpha)
    if row==2:
        # Compact specular droplets with a dark side and small directional highlights.
        d=np.zeros_like(x);lum=np.zeros_like(x)
        for k in range(8):
            xx,yy=rng.uniform(-.54,.54,2)
            xx+=.09*t*np.sin(k); yy+=(k%3-1)*.12*t
            rx=rng.uniform(.028,.115);ry=rx*rng.uniform(1.05,1.8)
            radial=((x-xx)/rx)**2+((y-yy)/ry)**2
            mask=smooth((1-radial)*3)
            highlight=np.exp(-((x-xx+.24*rx)/(.43*rx))**2-((y-yy+.34*ry)/(.35*ry))**2)
            lum=np.maximum(lum,mask*(.40+.60*highlight))
            d=np.maximum(d,mask)
        return rgba(np.stack([lum*.85,lum*.95,lum],2),d)
    # Three broad angular flakes, readable face/edge lighting even at short lifetime.
    im=Image.new('RGBA',(n*2,n*2)); draw=ImageDraw.Draw(im)
    for k in range(3):
        cx,cy=[(118,109),(84,145),(169,116)][k]
        cx+=int(14*t*(k-1));cy+=int(12*t*(k%2))
        shape=[(cx-16,cy-7),(cx+13,cy-17),(cx+20,cy+4),(cx-8,cy+13)]
        draw.polygon(shape, fill=(145,153,158,240))
        draw.polygon([shape[0],shape[1],(cx+2,cy+1)],fill=(222,231,236,255))
        draw.line(shape[:2],fill=(248,252,255,255),width=2)
    return im.resize((n,n),Image.Resampling.LANCZOS)
def glazing():
    # A laminated rosette, a diagonal stress fracture, a crescent and an off-centre star.
    result=Image.new('RGBA',(1024,1024))
    for k in range(4):
        size=1024
        im=Image.new('RGBA',(size,size)); d=ImageDraw.Draw(im);rng=np.random.default_rng(6620+k)
        origin=np.array([(448,498),(474,552),(590,459),(426,569)][k],dtype=float)
        nr=[14,8,11,16][k];base=rng.uniform(0,6.28)
        arms=[]
        def drawseg(a,b,w,fade):
            a=tuple(a);b=tuple(b); shade=int(fade*.56)
            d.line([a,b],(39,59,68,shade),width=max(2,w+2))
            d.line([(a[0],a[1]-1),(b[0],b[1]-1)],(202,226,240,int(fade)),width=max(1,w))
        for j in range(nr):
            theta=base+j*2*np.pi/nr+rng.uniform(-.12,.12)
            if k==1: theta=(.8 if j%2 else 3.94)+rng.uniform(-.65,.65)
            if k==2: theta=1.6+j/nr*4.85+rng.uniform(-.1,.1)
            length=rng.uniform(135,410);p=origin.copy();points=[p.copy()]
            for z in range(10):
                ph=theta+rng.normal(0,.15)
                q=p+np.array([np.cos(ph),np.sin(ph)])*length/10
                drawseg(p,q,round(3.2-2*z/10),215-12*z)
                if z in (2,4,6) and rng.random()<.78:
                    br=ph+rng.choice([-1,1])*rng.uniform(.35,.8); a=q.copy()
                    for s in range(rng.integers(2,5)):
                        b=a+np.array([np.cos(br),np.sin(br)])*rng.uniform(12,29);drawseg(a,b,1,126-17*s);a=b;br+=rng.normal(0,.17)
                p=q;points.append(q.copy())
            arms.append(points)
        if k!=1:
            for j in range(nr-1):
                for ring in [1,2,4]:
                    if rng.random()<.52:
                        a=arms[j][ring]; b=arms[j+1][ring]; m=(a+b)*.5+rng.normal(0,5,2)
                        drawseg(a,m,1,130);drawseg(m,b,1,118)
        result.paste(im.resize((512,512),Image.Resampling.LANCZOS),((k%2)*512,(k//2)*512))
    return result
def save_image(name,im,maxsize):
    p=fx/(name+'.png');im.save(p,optimize=True)
    s=(fx/'EnemyTracerSoft.png.meta').read_text('utf-8-sig')
    s=re.sub(r'^guid: .*','guid: '+uid(name+'.png'),s,flags=re.M)
    s=re.sub(r'maxTextureSize: \d+','maxTextureSize: '+str(maxsize),s)
    # Straight alpha with mips; UI-style 1-bit/block compression would damage translucent edges.
    Path(str(p)+'.meta').write_text(s,encoding='utf-8')
def material(name,template,tex,oldtex,add=False):
    p=fx/(name+'.mat');t=template.read_text('utf-8-sig')
    t=t.replace('m_Name: '+template.stem,'m_Name: '+name).replace(oldtex,uid(tex+'.png'))
    if template.name=='Fx_Dust.mat':
        # Near-eye falloff, independent of opaque/depth texture and of the active camera.
        t=t.replace('  m_ValidKeywords:\n','  m_ValidKeywords:\n  - _FADING_ON\n')
        t=t.replace('_CameraFadingEnabled: 0','_CameraFadingEnabled: 1')
        t=t.replace('_CameraNearFadeDistance: 1','_CameraNearFadeDistance: 0.22').replace('_CameraFarFadeDistance: 2','_CameraFarFadeDistance: 0.8')
        t=t.replace('_CameraFadeParams: {r: 0, g: Infinity','_CameraFadeParams: {r: 0.22, g: 1.724138')
    if add: t=t.replace('- _DstBlend: 10','- _DstBlend: 1').replace('- _Blend: 0','- _Blend: 2').replace('r: 1, g: 1, b: 1, a: 1','r: 1.65, g: 1.38, b: 1.22, a: 1')
    p.write_text(t,encoding='utf-8')
    m=re.sub('^guid: .*','guid: '+uid(name+'.mat'),Path(str(template)+'.meta').read_text('utf-8-sig'),flags=re.M)
    Path(str(p)+'.meta').write_text(m,encoding='utf-8')
if __name__=='__main__':
    for name,fn in [('RP_WakeVolume',volume),('RP_WakeDetail',detail)]:
        sheet=Image.new('RGBA',(n*4,n*4))
        for row in range(4):
            for f in range(4):
                sheet.paste(fn(row,f),(f*n,row*n))
        save_image(name,sheet,n*4)
    save_image('RP_GlazingCracks',glazing(),1024)
    for name,tex,add in [('RP_WakeVolumeMat','RP_WakeVolume',False),('RP_WakeDetailMat','RP_WakeDetail',False),('RP_WakeHotMat','RP_WakeDetail',True)]:
        material(name,fx/'Fx_Dust.mat',tex,'a5001d6366954664fbdf6eb8ef169eb3',add)
    material('RP_GlazingCracksMat',root/'Assets/Content/Effects/GlassCracks.mat','RP_GlazingCracks','2b45d4d0c3d0d2440afe445a4bd3fc7a')
    print('Authored 32 animation cells, four fracture variants, four materials.')
    print('RP_GlazingCracksMat GUID',uid('RP_GlazingCracksMat.mat'))
