"""Rebuild original city, weather, train, bunker and synchronized score assets.
Run with: python Tools/Audio/render_fryazino_soundscape.py
Deterministic additive/modal, filtered-noise, physical resonator and formant synthesis.
No recordings, samples, voices or external services are used.
"""
from pathlib import Path
import math, hashlib, re, sys, wave, collections
import numpy as np
from scipy import signal
from scipy.io import wavfile

ROOT=Path.cwd()
if not (ROOT/'Assets/Scenes/SovietCity.unity').is_file(): raise SystemExit('Run from RacingProject root')
BASE=ROOT/'Assets/Content/Sound/Generated'
BUNK=ROOT/'Assets/Resources/Bunker'
SR=32000
PI2=np.pi*2
rg=np.random.default_rng(42)
def seed(name):
    global rg
    rg=np.random.default_rng(int.from_bytes(hashlib.sha256(name.encode()).digest()[:8],'little'))
def time(n):return np.arange(int(n),dtype=np.float64)/SR
def seconds(d):return time(round(d*SR))
def osc(f,t):return np.sin(PI2*f*t)
def fm(freq):return np.sin(PI2*np.cumsum(freq)/SR)
def colored(n,lo,hi):
    n=int(n); hi=min(SR*.46, hi)
    x=rg.normal(0,1,n)
    sos=signal.butter(2,[max(16,lo),hi],btype='bandpass',fs=SR,output='sos')
    x=signal.sosfilt(sos,x)
    return x/(np.sqrt(np.mean(x*x))+1e-10)
def drift(t,hz=3):
    return np.interp(t,np.arange(int(np.ceil(t[-1]*hz))+2)/hz,rg.uniform(-1,1,int(np.ceil(t[-1]*hz))+2))
def smooth(a):return (lambda x:x*x*(3-2*x))(np.clip(a,0,1))
def env(t,atk,rel):return (1-np.exp(-t/atk))*np.exp(-t/rel)
def gate(t,a,b):return smooth(t/a)*smooth((t[-1]-t)/b)
def airy(t,lo,hi):return colored(len(t),lo,hi)
def add(a,x,start):
    k=int(round(start*SR));j=max(0,-k); k=max(0,k)
    n=min(len(a)-k,len(x)-j)
    if n>0:a[k:k+n]+=x[j:j+n]
def putloop(a,x,start):
    i=round(start*SR)%len(a);j=min(len(x), len(a)-i)
    a[i:i+j]+=x[:j]
    if j<len(x):a[:len(x)-j]+=x[j:]
def room(x,times,amps,circular=False):
    a=x.copy()
    for d,g in zip(times,amps):
        q=int(d*SR)
        if q<len(x):
            if circular:a+=np.roll(x,q)*g
            else:a[q:]+=x[:-q]*g
    return a
def metal(d,f,rat=(1,1.51,2.13,3.98,5.2),amps=(1,.55,.31,.16,.09),tail=.2):
    t=seconds(d);y=np.zeros(len(t))
    for k,(h,a) in enumerate(zip(rat,amps)):
        if f*h<SR*.43:y+=a*osc(f*h,t)*env(t,.0009+k*.00035,tail/(1+k*.45))
    return y
def click(d,low=300,high=6200,rel=.018):
    t=seconds(d);return np.tanh(airy(t,low,high)*.9)*env(t,.0007,rel)
def drops(a,rate,flo,fhi,hardness=.5):
    for st in rg.uniform(0,len(a)/SR,max(1,int(rate*len(a)/SR))):
        tt=seconds(rg.uniform(.016,.09));f=rg.uniform(flo,fhi);w=rg.uniform(.3,1)**2
        q=(fm(f*np.exp(-tt*4))*.52+airy(tt,750,min(9000,fhi*2))*.14)*env(tt,.0009,.006+hardness*.009)
        add(a,q*w,st)
def grains(a,count,make):
    for st in rg.uniform(0,len(a)/SR,count):add(a,make()*rg.uniform(.3,1.0)**2,st)
def pulse(t,base,amp=1):return np.maximum(0,np.sin(PI2*base*t))**amp
def settle(x,tgt=-19,peak=-3,loop=False,sustain=None):
    if loop and sustain is not None:
        N=round(sustain*SR); n=len(x)-N
        if n>0:
            w=np.linspace(0,np.pi/2,n)
            if x.ndim==2:w=w[:,None]
            x[:n]=np.sin(w)*x[:n]+np.cos(w)*x[N:N+n];x=x[:N]
    x=x-np.mean(x,axis=0)
    if not loop:
        na=min(round(.002*SR),len(x)//4);nz=min(round(.024*SR),len(x)//4)
        w=np.ones(len(x));w[:na]=smooth(np.linspace(0,1,na)); w[-nz:]=smooth(np.linspace(1,0,nz))
        x=x*(w if x.ndim==1 else w[:,None])
    rms=np.sqrt(np.mean(x*x));p=np.max(np.abs(x))
    return x*min(10**(tgt/20)/max(1e-9,rms),10**(peak/20)/max(1e-9,p))
records=[]
def save(p,x,tgt=-19,peak=-3,loop=False,sustain=None):
    assert p.parent in {BASE/g for g in ('Ambient','CityLife','Events','Music','Train','Weather')}|{BUNK},p
    x=settle(x,tgt,peak,loop,sustain); assert np.isfinite(x).all() and np.max(np.abs(x))>.015
    i16=np.round(x*32767).astype('<i2')
    wavfile.write(p,SR,i16)
    records.append((p.name,round(len(x)/SR,2),round(20*np.log10(np.max(np.abs(x))),1),round(20*np.log10(np.mean(x*x)**.5),1),loop))
def vox(t,f0,formants,amps,rough=.12,vibr=4.8):
    # Quasiperiodic glottal source with two subharmonics and slowly varying resonators.
    f=f0*(1+.008*np.sin(PI2*vibr*t)+rough*.09*drift(t,55))
    ph=np.cumsum(f)/SR
    source=signal.sawtooth(PI2*ph,width=.23)*(.68+.32*np.cos(np.pi*ph)**2)
    burr=rough*np.sin(np.pi*ph)*source+rough*.36*airy(t,280,3000)
    y=.10*source
    for fr,amp in zip(formants,amps):
        b,a=signal.iirpeak(fr,5.2,fs=SR);y+=amp*signal.lfilter(b,a,source+burr)
    return y


def atmosphere(group,name):
    idx=int(name[-1]) if name[-1].isdigit() else 0
    lp=False;target=-21;peak=-5
    def layout(d,loop=False):
        nonlocal lp
        lp=loop
        return seconds(d+(.18 if loop else 0)),d
    if name=='Ambient_Wind':
        t,d=layout(40,True);u=.6+.24*drift(t,.19);bed=airy(t,48,980)*u
        def side():
            a=.57*bed+airy(t,420,3400)*(.20+.09*drift(t,.53))
            a+=.06*fm(292+32*drift(t,.24))*(.15+.85*drift(t,.18)**2)*u
            for z,k in [(4.8,154),(18,213),(31,129)]:
                q=seconds(2.3);add(a,airy(q,k,6*k)*gate(q,.6,1.3)*.035,z+rg.random())
            return a
        x=np.column_stack([side(),side()]);target=-25
    elif name=='Ambient_Fire':
        t,d=layout(12,True);x=airy(t,60,460)*(.10+.055*drift(t,6))
        x+=airy(t,550,3400)*(.043+.035*drift(t,7))
        grains(x,310,lambda: .65*click(.095,400,7600,rg.uniform(.0015,.018)))
        grains(x,28,lambda: metal(.09,rg.uniform(80,230),tail=.014)*.19)
        target=-23
    elif name=='Distant_Siren':
        t,d=layout(19.2);sw=.5-.5*np.cos(PI2*t/6.4);freq=258+152*sw+1.5*drift(t,.5)
        ph=PI2*np.cumsum(freq)/SR
        x=(np.sin(ph)+.39*np.sin(ph*2)+.18*np.sin(ph*3))*(.33+.67*sw)*gate(t,2.1,3)
        x=room(x,[.23,.52],[.24,.13]);target=-22
    elif name.startswith('Distant_') or name=='DistantShelling' or 'Artillery_Launch' in name or 'Thunder' in name:
        storm='Thunder' in name;crackle='Gunfire' in name
        d= (8.5+idx*.7 if storm else 5.3+idx*.34 if crackle else 4.8+idx*.39)
        t,d=layout(d);x=np.zeros(len(t))
        offsets=(np.cumsum(rg.uniform(.16,.42,rg.integers(3,8))).tolist()+[d*.62,d*.69] if crackle else [0.07,.19+d*.12,.3+d*.29,d*.46])
        for j,st in enumerate(offsets):
            q=seconds(min(d-st,3.8 if storm else 1.65))
            scale=rg.uniform(.6,1)/(1+.18*j)
            f=rg.uniform(38,59);mass=fm(f+35*np.exp(-q/.17))*np.exp(-q/.29)*.40
            y=(mass+airy(q,26,140)*.68+airy(q,105,870 if not storm else 1550)*np.exp(-q/.32)*.45)
            y*=env(q,.010 if crackle else rg.uniform(.014,.093),.31 if crackle else rg.uniform(.65,1.32))
            add(x,y*scale,st)
        x=room(x,[.183,.314,.497,.767,.993],[.42,.28,.20,.14,.08]);target=-21 if storm else -25
    elif name.startswith('Crow'):
        flock='Flock' in name;t,d=layout(2.8 if flock else [1.01,1.42,.85][idx])
        x=np.zeros(len(t));starts=[.03,.19,.52,.79,1.19,1.62,1.93] if flock else ([.03,.61] if idx==1 else [.035])
        for j,st in enumerate(starts):
            q=seconds(min(d-st,rg.uniform(.32,.54)));f=rg.uniform(385,495)
            f0=f*(.91+.2*np.sin(np.pi*q/q[-1])-.16*q/q[-1])*(1+.07*np.sin(PI2*37*q))
            y=vox(q,f0,[1450,2390,3180],[2,1.2,.7],rough=.42)
            y+=.16*airy(q,1300,3600)*(.2+.8*pulse(q,43,2))
            add(x,y*gate(q,.025,.11)*rg.uniform(.65,1),st)
        x=room(x,[.087,.168],[.15,.06]);target=-20 if not flock else -23
    elif name.startswith('Dog'):
        yelp='Yelp' in name;t,d=layout(.88 if yelp else [1.10,.82,1.28][idx]);x=np.zeros(len(t))
        starts=[.025] if yelp or idx==1 else [.026,.46+idx*.05]
        for j,st in enumerate(starts):
            q=seconds(.47 if yelp else rg.uniform(.24,.38));u=q/q[-1];f=(470 if yelp else [127,190,154][idx])*rg.uniform(.94,1.05)
            f0=f*(.65+.65*np.sin(np.pi*(u*.88+.06))-.27*u)
            y=vox(q,f0,[650 if not yelp else 970,1350,2300],[2.5,1.55,.65],rough=.37 if not yelp else .12)
            y+=airy(q,420,1650)*env(q,.009,.071)*.21
            add(x,y*gate(q,.013,.11)*(.9+.1*drift(q,30)),st)
        x=room(x,[.066,.136,.24],[.24,.15,.07]);target=-19
    elif name in ['Rain','Rain_Roof']:
        roof=name.endswith('Roof'); t,d=layout(8 if roof else 12,True);u=.92+.08*drift(t,.55)
        if roof:
            x=(airy(t,230,1450)*.20+airy(t,1500,7100)*.12)*u;drops(x,38,450,1470,.92)
            grains(x,int(d*9),lambda:metal(.071,rg.uniform(280,510),(1,1.78,3.39),(.43,.2,.08),.018))
        else:
            x=(airy(t,60,950)*.29+airy(t,1220,8600)*.27)*u; drops(x,62,1480,4200,.24)
        target=-21 if roof else -23;peak=-4.5
    elif 'Water_Splash' in name:
        t,d=layout(1.71+idx*.53);u=idx*.16
        x=(airy(t,48,750)*.83*env(t,.018,.125+u)+airy(t,470,5100)*.52*env(t,.029,.21+u))
        for st in rg.uniform(.05,1.35,76+35*idx):
            q=seconds(.092);f=rg.uniform(650,2700);y=fm(f*np.exp(q*3.1))*env(q,.0014,.011)
            add(x,y*rg.uniform(.03,.34)*np.exp(-st),st)
        x=room(x,[.041,.095,.15],[.18,.08,.04]);target=-18;peak=-3
    else: raise ValueError(name)
    return x,target,peak,lp,d


def machines(name):
    lp=False;target=-20;peak=-4
    idx=int(name[-1]) if name[-1].isdigit() else 0
    def layout(d,loop=False):
        nonlocal lp
        lp=loop
        return seconds(d+(.18 if loop else 0)),d
    if name=='Train_Pass':
        t,d=layout(8.5,True)
        x=.39*airy(t,35,210)*(.82+.18*osc(2.94,t))+.18*airy(t,245,1650)
        x+=.085*fm(279+8*drift(t,.8))+.09*fm(563+8.7*osc(.6,t))
        for st in np.arange(0,d+.1,.87):
            for delay in (0,.107,.416,.512):
                q=seconds(.31)
                hit=metal(.31,rg.uniform(72,115),(1,2.38,4.9,8.1),(.48,.35,.13,.06),.094)+airy(q,110,2100)*env(q,.002,.033)*.42
                add(x,hit*rg.uniform(.71,1),st+delay)
        target=-18
    elif name=='Train_Horn':
        t,d=layout(3.13);win=(smooth(t/.10)*smooth((1.11-t)/.10)+smooth((t-1.28)/.12)*smooth((2.44-t)/.20))
        x=np.zeros(len(t))
        for f,g in [(277,.65),(349,.46),(413,.37)]:
            fq=f*(1-.03*np.exp(-t/.23))+.65*drift(t,6);ph=PI2*np.cumsum(fq)/SR
            x+=g*(np.sin(ph)+.30*np.sin(2*ph)+.23*np.sin(3*ph)+.08*np.sin(5*ph))
        x=room((x+.08*airy(t,420,2500))*win,[.12,.28,.46],[.25,.13,.07]);target=-16
    elif name=='Crossing_Bell':
        t,d=layout(1.44,True);x=np.zeros(len(t));q=seconds(1.12)
        for st in (-.68,.04,.76,1.48):
            y=metal(1.12,880,(1,1.51,2.042,2.64,4.13),(.44,.55,.42,.18,.063),.38)
            add(x,y+click(1.12,980,5500,.003)*.33,st)
        target=-18
    elif name=='Crossing_Drive':
        t,d=layout(3,True);p=PI2*np.cumsum(105+.8*osc(2.2,t)+1.4*drift(t,2))/SR
        x=(np.sin(p)*.25+np.sin(2*p)*.15+np.sin(4*p)*.08)*(.72+.28*pulse(t,8,2))
        x+=airy(t,180,2100)*(.07+.14*pulse(t,16,6));target=-21
    elif name in ['Crossing_Latch','Pole_Crack','Pole_Crash'] or name.startswith('DogClank'):
        timber=name.startswith('Pole');crash='Crash' in name
        t,d=layout(1.72 if crash else .95 if timber else .48+idx*.065);x=np.zeros(len(t))
        for j,st in enumerate(([.008,.07,.17,.33,.41,.62] if crash else [.009,.055,.12] if timber else [.01,.069])):
            q=seconds(min(d-st,.57));f=(88 if crash else 139 if timber else [220,171,264][idx])*rg.uniform(.90,1.1)
            y=metal(len(q)/SR,f,(1,1.73,2.79,4.76,8.11),(1,.57,.45,.24,.13),.089 if timber else .126)
            y+=airy(q,100 if timber else 420,3100 if timber else 6800)*env(q,.0011,.024 if timber else .008)*.66
            add(x,y/(1+j*.68),st)
        x=room(x,[.032,.073,.118],[.23,.14,.08]);target=-19
    elif name.startswith('Arc_'):
        loop='Loop' in name;t,d=layout(3.2 if loop else .5+idx*.09,loop)
        crack=(.4+.6*pulse(t,99,9))*(.15+.85*drift(t,38)**2)
        x=(.55*airy(t,1100,6200)+.17*airy(t,110,1200))*crack
        x+=.15*osc(100,t)+.065*osc(300,t)
        if not loop:x*=env(t,.0014,.064+idx*.036)
        else:x+=.05*airy(t,4000,8000);target=-23
    elif name.startswith('Artillery_Whistle'):
        t,d=layout(1.4);u=t/d;f=(665+48*idx)*(1+.61*u+.12*u*u)
        # Stylized in-game rising warning; deliberately unlike rain or ambient machinery.
        x=(fm(f)+.21*fm(f*1.50)+.13*airy(t,1600,5400))*(.1+.9*u**1.5)*gate(t,.08,.063)
        x=room(x,[.042,.105],[.14,.08]);target=-19
    elif name=='BunkerVent':
        t,d=layout(9,True);p=PI2*np.cumsum(43+.26*drift(t,2))/SR
        x=.34*airy(t,40,360)+.14*airy(t,520,1320)*(.8+.2*np.sin(p))
        x+=.21*np.sin(p)+.20*np.sin(5*p)+.10*np.sin(10*p)*(.85+.15*drift(t,2));target=-25
    elif name=='BunkerLampBuzz':
        t,d=layout(4,True);x=(.17*osc(100,t)+.095*osc(200,t)+.035*osc(600,t)+.016*osc(2300,t))*(.85+.15*drift(t,4))
        x+=airy(t,1750,4150)*(.008+.015*pulse(t,100,6));target=-26
    elif name=='AlarmKlaxon':
        t,d=layout(1,True);u=t%1;envp=smooth(u/.057)*smooth((.61-u)/.12)
        freq=235+41*smooth(u/.14)-21*smooth((u-.46)/.15)
        ph=PI2*np.cumsum(freq)/SR
        x=(np.sin(ph)+.46*np.sin(3*ph)+.18*np.sin(5*ph)+.13*airy(t,350,2400))*envp;target=-17
    elif name in ['TerminalClick','TerminalHover','ToggleSnap']:
        hover='Hover' in name;toggle='Toggle' in name
        t,d=layout(.27 if hover else .34 if toggle else .38)
        x=metal(d,720 if hover else 220 if toggle else 405,(1,1.84,2.73,4.51),(.36,.26,.12,.07),.022 if hover else .038)
        add(x,click(.09,240 if toggle else 1150,4000,.006)*(.16 if hover else .4),.006)
        add(x,metal(.10,158 if toggle else 890 if hover else 530,tail=.015)*.32,.04)
        if not toggle:x+=.049*osc(1150 if hover else 1520,t)*env(t,.015,.037)
        target=-28 if hover else -21
    elif name=='DoorCreak':
        t,d=layout(3.02);f=77+31*np.sin(np.pi*t/d)+6*drift(t,7)
        phase=PI2*np.cumsum(f)/SR
        x=(.4*np.sin(phase)+.23*np.sin(phase*3)+.12*np.sin(phase*7))*(.3+.7*drift(t,10)**2)
        x+=airy(t,145,1850)*(.16+.39*pulse(t,14,9))
        x*=gate(t,.35,.26);add(x,metal(.65,74,tail=.16)*.8,2.34)
        x=room(x,[.026,.061,.118],[.25,.17,.10]);target=-19
    elif name=='WheelRatchet':
        t,d=layout(1.86);x=airy(t,140,740)*gate(t,.12,.43)*.13
        for j,st in enumerate(np.linspace(.07,1.44,19)+.032*np.sin(np.arange(19)*.36)):
            bar=metal(.18,rg.uniform(162,226),(1,2.14,3.8,7.17),(.65,.46,.20,.09),.041)
            add(x,bar+click(.18,1250,5600,.007)*.43,st)
        target=-22
    else: raise ValueError(name)
    return x,target,peak,lp,d

def radio(name):
    idx=int(name[-1]) if name[-1].isdigit() else 0
    if any(s in name for s in ('Squelch','Tune_')):
        on=name.endswith(('In','On'));t=seconds(.34 if on else .26)
        q=(airy(t,700,3900)*env(t,.001 if on else .01,.041)+.42*fm(800+1600*np.exp(-t/.043))*env(t,.002,.042))
        add(q,metal(.09,345,tail=.008)*.7,.015)
        if 'Tune' in name:
            q+=.29*fm(500+750*np.exp(-t/(.078 if on else .024)))*env(t,.009,.06)
        return q,-22,-4,False,t[-1]
    bunker=name=='BunkerRadio'; intercept='Intercept' in name
    d=13 if bunker else [1.73,1.91,2.25,2.05][idx]; t=seconds(d+(.18 if bunker else 0));x=np.zeros(len(t))
    x+=airy(t,600,3150)*(.012+.014*drift(t,8)**2)
    if bunker:starts=[.61,4.2,8.1,10.6]
    else:starts=[.075]
    for s in starts:
        st=s
        for j in range(8+idx%3):
            q=seconds(rg.uniform(.105,.205))
            if st+q[-1]>len(t)/SR-.10:break
            forms=rg.choice([[700,1210,2670],[425,1880,2640],[315,880,2090],[530,1560,2550],[310,2200,2880]],axis=0)
            f=(116 if intercept else 149)*(1+.08*idx)*rg.uniform(.9,1.12)
            syll=vox(q,f*(1.06-.22*q/q[-1]+.045*drift(q,10)),forms,[2.5,1.35,.8],rough=.24)
            y=syll*gate(q,.024,.052)+airy(q,1550,3200)*env(q,.002,.017)*.15
            add(x,y*rg.uniform(.45,.84),st)
            st+=q[-1]+rg.uniform(.01,.048)+(rg.uniform(.08,.14) if j==3 else 0.)
    x=signal.sosfilt(signal.butter(4,[415 if intercept else 310,2430 if intercept else 2930],btype='bandpass',fs=SR,output='sos'),np.tanh(2.2*x))
    if intercept:x*=.94+.06*np.sin(PI2*52.3*t)
    return x,-27 if bunker else -17,-5,bunker,d


def hz(m):return 440*2**((m-69)/12)
def note(m,d,patch):
    t=seconds(d);f=hz(m);p=PI2*f*t
    if patch=='felt':
        det=1.0021+.0007*rg.random()
        y=(.53*np.sin(p)+.29*np.sin(det*p)+.19*np.sin(2.003*p)*np.exp(-t/.56)+.14*np.sin(3.008*p)*np.exp(-t/.22)+.04*np.sin(6.018*p)*np.exp(-t/.09))
        y*=env(t,.007,.94)*gate(t,.002,.14)
        return y+.065*airy(t,510,2550)*env(t,.0013,.017)
    if patch=='pad':
        f0=f*(1+.0017*np.sin(PI2*3.1*t));q=PI2*np.cumsum(f0)/SR
        y=np.sin(q)+.42*np.sin(1.0027*q)+.19*np.sin(1.996*q)+.12*np.sin(3.005*q)
        return (y+.035*airy(t,300,1200))*.55*gate(t,.75,.9)*(.84+.16*np.sin(1.6*t))
    if patch=='bass':
        f0=f*(1+.022*np.exp(-t/.022));p=PI2*np.cumsum(f0)/SR
        y=np.sin(p)+.38*np.sin(2*p)*np.exp(-t/.20)+.23*np.sin(3*p)*np.exp(-t/.15)+.15*np.sin(5.004*p)*np.exp(-t/.07)
        return np.tanh(1.15*y)*env(t,.005,.32)*gate(t,.0009,.055)
    if patch=='bow':
        f0=f*(1+.0028*np.sin(PI2*5.2*t)+.002*drift(t,6));p=PI2*np.cumsum(f0)/SR
        y=sum((1/k**1.18)*np.sin(k*p) for k in range(1,11))
        return .72*y*gate(t,.11,.21)+.026*airy(t,600,2400)*env(t,.022,.18)
    if patch=='pluck':
        return (np.sin(p)+.37*np.sin(2.005*p)+.28*np.sin(3.014*p)*np.exp(-t/.17)+.18*np.sin(4*p+.56*np.sin(1.503*p))*np.exp(-t/.08))*env(t,.003,.16)*gate(t,.001,.065)
def perc(typ):
    if typ=='kick':
        t=seconds(.47);return np.tanh(1.2*fm(47+88*np.exp(-t/.037))*np.exp(-t/.14))+.07*airy(t,600,2500)*env(t,.001,.012)
    if typ=='sn':
        t=seconds(.42);return .47*fm(180+33*np.exp(-t/.025))*env(t,.003,.09)+.53*airy(t,750,6400)*env(t,.001,.096)+.2*airy(t,160,770)*env(t,.004,.14)
    if typ=='brush':
        t=seconds(.21);return .43*airy(t,2400,8300)*env(t,.017,.041)
    return metal(.24,rg.uniform(630,830),(1,1.52,2.77,3.98,5.63),(.3,.25,.16,.085,.045),.068)
def score(name):
    clear=name.endswith('Clear');dur=6.9 if clear else 40.;t=seconds(dur);x=np.zeros(len(t))
    B=.625;bar=4*B;roots=[38,38,34,41,38,36,31,33]
    def hit(b,m,d,patch,v=1,late=0):
        s=b*B+late; q=note(m,d,patch)*v
        (add if clear else putloop)(x,q,s)
    if clear:
        for b,p,v in [(0,50,1),(.48,57,.7),(1,60,.55),(1.5,64,.78),(2.5,62,.62),(3.75,57,.46),(4.5,62,.58)]:
            hit(b,p,2.25,'felt',v)
        for p in (38,53,57,62):hit(.05,p,4.01,'pad',.23)
        y=room(x,[.063,.149,.259],[.18,.13,.09]);return np.column_stack((y,room(x,[.082,.175,.273],[.18,.13,.09]))),-23,-6,False,dur
    for b in range(16):
        root=roots[b//2]; major=b//2 in (2,3,7);offset=b*4;third=4 if major else 3
        if name.endswith('Calm'):
            if b%2==0:
                for k,v in [(0,.72),(7,.39),(12+third,.40)]:
                    hit(offset,root+k,5.29,'pad',v,late=.015*(k%5))
            melody=[[19,22,17],[15,19,14],[19,24,16],[19,14,17]][(b//4)%4]
            for i,beat in enumerate([.03,1.57,3.10] if b%2==0 else [.52,2.56]):
                hit(offset+beat,root+melody[i],1.61,'felt',[.60,.31,.39][i]*(.82 if b%2 else 1))
        elif name.endswith('Pulse'):
            for j,(beat,off) in enumerate([(0,0),(.75,0),(1.5,7),(2.5,0),(3.25,12 if b%4!=3 else 10)]):
                hit(offset+beat,root-0+off,.33 if j in (1,3) else .46,'bass',[.9,.47,.65,.76,.53][j],.004*(j%3))
        elif name.endswith('Drums'):
            for j,(beat,ty,v) in enumerate([(0,'kick',.97),(.5,'brush',.25),(1.0,'metal',.34),(1.55,'brush',.39),(2,'sn',.66),(2.51,'brush',.22),(2.76,'kick',.61),(3,'metal',.22),(3.52,'brush',.33)]):
                putloop(x,perc(ty)*v,(offset+beat)*B+.006*(j%2))
            if b%4==3:
                for k in range(3):putloop(x,perc('sn')*(.13+.05*k),(offset+3.26+k*.24)*B)
        elif name.endswith('Tension'):
            pitch=[12,19,12+third,14,19,12,22,17] if b%2==0 else [12,19,12+third,14,22,17,19,14]
            for j in range(8):
                hit(offset+j*.5,root+pitch[j],.36 if j%3==0 else .229,'pluck',[.54,.22,.38,.26][j%4],.011*(j%2))
            if b%4==2:hit(offset+1.5,root+26,1.63,'bow',.25)
        elif name.endswith('Boss'):
            for j,(beat,d,off) in enumerate([(0,1.23,7),(2.55,.72,12),(3.51,.45,10)]):
                hit(offset+beat,root+off,d,'bow',[.57,.48,.34][j])
            if b%4==3:putloop(x,metal(.96,146,(1,1.49,2.61,4.7),(.42,.27,.15,.07),.19),(offset+3.12)*B)
    # A short stereo room cements the five parts. Bass stays in the middle.
    dry=x.copy()
    if name.endswith('Pulse'):L=room(x,[.042,.157],[.042,.023],True);R=room(x,[.055,.186],[.042,.025],True)
    else:L=room(x,[.046,.127,.258],[.15,.095,.07],True);R=room(x,[.059,.158,.284],[.15,.10,.065],True)
    aim={'Calm':-24.5,'Pulse':-23.5,'Drums':-23.,'Tension':-27.,'Boss':-26.}
    return np.column_stack((L,R)),aim[name.split('_')[1]],-7,True,None


def run():
    fresh=('Train/Crossing_Drive','Train/Crossing_Latch','Events/Radio_Tune_On','Events/Radio_Tune_Off')
    extra=[(BASE/s).with_suffix('.wav') for s in fresh]
    # Explicit ownership: adding a new WAV to these folders does not make it an input or a target.
    manifest={
        'Ambient':'Ambient_Fire Ambient_Wind Distant_Explosion_1 Distant_Explosion_2 Distant_Gunfire_1 Distant_Gunfire_2 Distant_Gunfire_3 Distant_Siren',
        'CityLife':'Crow_Caw_0 Crow_Caw_1 Crow_Caw_2 Crow_Flock Dog_Bark_0 Dog_Bark_1 Dog_Bark_2 Dog_Yelp',
        'Events':'Arc_Crack_0 Arc_Crack_1 Arc_Crack_2 Arc_Loop Artillery_Launch_0 Artillery_Launch_1 Artillery_Whistle_0 Artillery_Whistle_1 Artillery_Whistle_2 Pole_Crack Pole_Crash Radio_Hq_0 Radio_Hq_1 Radio_Hq_2 Radio_Hq_3 Radio_Intercept_0 Radio_Intercept_1 Radio_Intercept_2 Radio_Squelch_In Radio_Squelch_Out',
        'Weather':'Rain Rain_Roof Thunder_0 Thunder_1 Water_Splash_0 Water_Splash_1',
        'Train':'Train_Pass Train_Horn Crossing_Bell',
        'Music':'Music_Calm Music_Drums Music_Pulse Music_Tension Music_Boss Music_Clear',
        'Bunker':'AlarmKlaxon BunkerLampBuzz BunkerRadio BunkerVent DistantShelling DogClank_0 DogClank_1 DogClank_2 DoorCreak TerminalClick TerminalHover ToggleSnap WheelRatchet'
    }
    paths=set(extra)
    for folder,names in manifest.items():
        dest=BUNK if folder=='Bunker' else BASE/folder
        paths.update(dest/(name+'.wav') for name in names.split())
    assert len(paths)==68
    for p in sorted(paths):
        name=p.stem;k=p.parent.name;seed(k+'/'+name)
        if k=='Music':params=score(name)
        elif name.startswith('Radio_') or name=='BunkerRadio':params=radio(name)
        elif k in ('Ambient','CityLife','Weather') or name=='DistantShelling' or 'Artillery_Launch' in name:params=atmosphere(k,name)
        else:params=machines(name)
        save(p,*params)
        if p in extra:
            rel=str(p.relative_to(BASE).with_suffix('')).replace('\\','/')
            guid=hashlib.md5(('fryazino-world-audio-v2/'+rel).encode()).hexdigest()
            meta=Path(str(p)+'.meta')
            if not meta.exists():
                template=Path(str(BASE/'Train/Train_Horn.wav')+'.meta').read_bytes()
                meta.write_bytes(re.sub(rb'(?m)^guid: [a-f0-9]{32}',('guid: '+guid).encode(),template,count=1))
            else: assert ('guid: '+guid) in meta.read_text('utf-8-sig')
        if k=='Music':
            meta=Path(str(p)+'.meta');old=meta.read_bytes();new=old.replace(b'forceToMono: 1',b'forceToMono: 0')
            if old!=new:meta.write_bytes(new)
    for r in records: print(*r,sep=' | ')
    print('Rendered',len(records),'original cues.')
if __name__=='__main__':run()
