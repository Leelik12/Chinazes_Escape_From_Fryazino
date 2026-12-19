"""Original Fryazino car-radio instrumental catalog. No samples, voice or third-party music.
Run from the checkout root: python -B Tools/Audio/render_fryazino_radio.py
Arrangement in bars; export stereo PCM and stable, streaming Unity AudioImporters.
"""
from pathlib import Path
import math, re, hashlib, sys
import numpy as np
from scipy import signal
from scipy.io import wavfile

SR=44100; T=2*np.pi
PATH=Path('Assets/Content/Sound/HasanMusik')
assert PATH.is_dir() and Path('Assets/Scenes/SovietCity.unity').is_file(), 'Run from RacingProject'
GUID_NS='fryazino-original-radio-v1/'
def hz(k):return 440*2**((k-69)/12)
def tim(d):return np.arange(round(d*SR))/SR
def sat(x):return np.tanh(x)
def e(t,a,r):return (1-np.exp(-t/a))*np.exp(-t/r)
def smooth(t):return np.minimum(1,np.maximum(0,t))**2*(3-2*np.minimum(1,np.maximum(0,t)))
def w(t,a,r):return smooth(t/a)*smooth((t[-1]-t)/r)
def noise(n,lo,hi):
    a=signal.sosfilt(signal.butter(2,[lo,hi],fs=SR,btype='bandpass',output='sos'),rng.normal(0,1,n))
    return a/(np.sqrt(np.mean(a*a))+1e-8)
def osc(t,f,phase=0):return np.sin(T*t*f+phase)
def phase(f):return T*np.cumsum(f)/SR
def drum(kind,kit):
    if kind=='kick':
        t=tim(.47);k=[51,63,45,57][kit];p=phase(k+(100+11*kit)*np.exp(-t/.038))
        body=sat(1.38*np.sin(p))*np.exp(-t/[.17,.145,.22,.123][kit]);beater=.17*noise(len(t),940,5200)*e(t,.0007,.008)
        return (body+beater)*w(t,.0006,.03)
    if kind=='sn':
        t=tim([.27,.345,.39,.255][kit]);f=[188,165,216,183][kit];p=phase(f+40*np.exp(-t/.023))
        y=.44*np.sin(p)*np.exp(-t/.074)+.26*np.sin(1.457*p)*np.exp(-t/.055)
        y+=noise(len(t),600,7550)*.46*e(t,.0016,[.087,.13,.145,.077][kit])
        if kit in (0,2):
            for d in (.0,.015,.029):y+=.19*noise(len(t),500,1950)*e(np.maximum(0,t-d),.001,.022)
        return y*w(t,.0006,.03)
    if kind in ('tick','hat','open','ride'):
        d={'tick':.09,'hat':.13,'open':.31,'ride':.52}[kind];t=tim(d)
        decay={'tick':.016,'hat':.036,'open':.115,'ride':.175}[kind]; f=5435+rng.uniform(-85,85)
        y=.27*noise(len(t),3800 if kind=='ride' else 5400,14300)
        for k in (1,1.34,1.58,2.095):y+=.062*osc(t,f*k)
        return y*e(t,.0009,decay)*w(t,.0005,.02)
    if kind=='tom':
        t=tim(.48);p=phase(rng.choice([108,133,155])+67*np.exp(-t/.055));return (.84*np.sin(p)+.21*np.sin(p*1.52))*e(t,.002,.122)
    if kind=='rim':
        t=tim(.16);return (.49*osc(t,662)+.27*osc(t,1291)+.18*noise(len(t),1200,4100))*e(t,.0012,.029)
    if kind=='crash':
        t=tim(1.72);m=.82+.17*np.sin(T*34.7*t)*np.sin(T*48.1*t);return noise(len(t),2100,14100)*m*e(t,.002,.38)
def instr(kind,midi,d,kit):
    t=tim(d);f=hz(midi);p=T*f*t
    if kind=='bass':
        p=phase(f*(1+.013*np.exp(-t/.028)) + 0*t)
        env=e(t,.006,[.43,.30,.34,.34][kit])*w(t,.002,.047)
        band=np.exp(-t/.094);y=np.sin(p)+.31*np.sin(2*p)+band*(.32*np.sin(3*p)+.19*np.sin(4*p)+.11*np.sin(6*p))
        if kit==2:y+=.19*np.sin(2*p+2.35*band*np.sin(p*.5))
        if kit==1:y+=.075*noise(len(t),170,1500)*np.exp(-t/.035)
        return sat(1.1*y)*env
    if kind=='keys':
        det=rng.uniform(1.0008,1.0027)
        y=(.53*np.sin(p)+.23*np.sin(det*p)+.23*np.sin(2.003*p)*np.exp(-t/.65)+.16*np.sin(3.008*p)*np.exp(-t/.32)+.067*np.sin(6.008*p)*np.exp(-t/.10))
        y+=.035*noise(len(t),660,2150)*np.exp(-t/.028)
        return y*e(t,.008,.98)*w(t,.001,.11)
    if kind=='rhodes':
        y=np.sin(p+.9*np.exp(-t/.31)*np.sin(2*p))+.19*np.sin(2.001*p)+.19*np.sin(3.01*p)*np.exp(-t/.4)
        return y*e(t,.004,1.15)*w(t,.001,.095)
    if kind=='string':
        p=phase(f*(1+.0017*np.sin(T*4.4*t)+.00074*np.sin(T*.58*t)))
        def layer(p0):return sum(np.sin(j*p0)/j**1.35 for j in range(1,9))
        y=.47*layer(p)+.27*layer(1.00175*p)+.18*layer(.9986*p)
        return y*w(t,min(.28,d*.2),min(.32,d*.24))
    if kind in ('guitar','leadg'):
        long=kind=='leadg';ph=phase(f*(1+(.004 if long else .0012)*np.sin(T*(4.7 if long else 3.2)*t)*smooth(t/.16)))
        pick=.20 if kit==1 else .27
        y=np.zeros(len(t))
        for j in range(1,16):
            if j*f>.44*SR:break
            y+=(np.sin(j*ph)*np.sin(np.pi*j*pick)/j**.94)*np.exp(-t*(.86+j*.72)/(1.46 if long else 1))
        y+=.08*noise(len(t),1300,5200)*np.exp(-t/.014)
        y=sat(y*(1.9 if long else 1.33))
        return y*w(t,.002,min(.088,d*.16))
    if kind=='synth':
        bend=.012 if kit in (0,3) else .005
        ph=phase(f*(1-bend*np.exp(-t/.045)+.0019*np.sin(T*5.2*t)*smooth(t/.12)))
        env=e(t,.010,.91)*w(t,.002,min(.12,d*.20));filt=.15+.85*np.exp(-t/.20)
        y=(np.sin(ph)+.25*np.sin(2*ph)*filt+.23*np.sin(3*ph)*filt+.12*np.sin(5.004*ph)*filt+.19*np.sin(ph*1.0028))
        return sat(y*1.18)*env
    if kind=='arp':
        p=phase(f+np.zeros(len(t)));y=np.sin(p+(.42+2*np.exp(-t/.075))*np.sin(1.5*p))+.22*np.sin(2.008*p)
        return y*e(t,.003,.19)*w(t,.001,.037)
# Each has its own form, meter accent, bass pattern, motif, harmony and sonic identity.
TRACKS=[
 dict(name='Koltsevaya_102',title='Koltsevaya 102',bpm=122,home=40,kit=0,style='night-disco',
      harm=[(0,(0,3,7,10)),(-4,(0,4,7,11)),(-2,(0,4,7,9)),(-5,(0,3,7,10))],
      shape=[('in',4),('a',8),('b',8),('break',4),('a2',8),('b2',8),('out',4)],
      ma=[(0,7,.55),(.78,10,.37),(1.5,12,.81),(2.74,10,.34),(3.25,7,.57)],
      mb=[(0,15,.88),(1.0,12,.43),(1.52,10,.40),(2.05,7,.80),(3.02,14,.60)]),
 dict(name='Concrete_Dawn',title='Concrete Dawn',bpm=109,home=38,kit=1,style='postpunk',
      harm=[(0,(0,3,7,14)),(5,(0,3,7,10)),(-4,(0,4,7,14)),(-2,(0,4,7,9))],
      shape=[('in',4),('a',8),('b',8),('break',4),('a2',8),('b2',8),('out',4)],
      ma=[(.49,12,.76),(1.50,7,.37),(2,5,.95),(3.25,3,.40)],
      mb=[(0,12,1.3),(1.55,10,.52),(2.30,7,.43),(3,5,.87)]),
 dict(name='Night_Dispatch',title='Night Dispatch',bpm=93,home=43,kit=2,style='dub-breaks',
      harm=[(0,(0,3,7,14)),(-2,(0,3,7,10)),(-5,(0,3,7,10)),(-7,(0,3,7,14))],
      shape=[('in',4),('a',8),('b',8),('break',4),('b2',8),('out',4)],
      ma=[(.33,10,.29),(.75,7,.69),(1.95,3,.4),(2.72,5,.43),(3.38,7,.39)],
      mb=[(0,12,.76),(1.24,10,.61),(2.17,7,.36),(2.76,3,.65)]),
 dict(name='Northbound_Express',title='Northbound Express',bpm=151,home=42,kit=3,style='motorik',
      harm=[(0,(0,3,7,14)),(-2,(0,4,7,11)),(-7,(0,3,7,10)),(-4,(0,4,7,14))],
      shape=[('in',4),('a',8),('b',8),('break',4),('a2',8),('b2',12),('out',4)],
      ma=[(0,0,.37),(.5,7,.37),(1.5,12,.72),(2.72,10,.37),(3.24,7,.55)],
      mb=[(0,15,1.25),(1.48,14,.39),(2.0,12,.62),(3,7,.69)])
]
def render(tr):
    global rng
    name=tr['name'];rng=np.random.default_rng(int(hashlib.sha256(name.encode()).hexdigest()[:9],16));kit=tr['kit'];beat=60/tr['bpm'];bar=beat*4;nb=sum(s for _,s in tr['shape']);N=round((nb*bar+1.65)*SR)
    mix=np.zeros((N,2),dtype=np.float32);send=np.zeros_like(mix)
    def place(x,st,g,pan=0,rv=.04):
        k=round(st*SR);j=max(0,-k);k=max(k,0);n=min(len(x)-j,N-k)
        if n<1:return
        p=(pan+1)*np.pi/4;v=x[j:j+n]*g
        mix[k:k+n,0]+=v*np.cos(p);mix[k:k+n,1]+=v*np.sin(p)
        if rv>0:send[k:k+n,0]+=v*rv*np.cos(p);send[k:k+n,1]+=v*rv*np.sin(p)
    def chord(notes,root,kind,st,d,v,pan=0,spread=.48,rv=.18):
        for j,it in enumerate(notes):
            # Realistic stagger and alternating sides, keep mid/side correlation in a car.
            place(instr(kind,root+it,d,kit),st+j*(.009 if kind in ('guitar','keys','rhodes') else .016),v*(1-.055*j),pan+spread*((j%3)-1),rv)
    def beatset(events,b0):
        for b,kind,g in events:
            jitter=rng.uniform(-.005,.006) if kind!='kick' else 0
            pan={'sn':.05,'kick':0,'rim':.21,'hat':-.29,'open':-.24,'tick':.25,'ride':.29,'crash':-.24,'tom':.20}[kind]
            place(drum(kind,kit),b0+b*beat+jitter,g*rng.uniform(.94,1.04),pan,.045 if kind=='kick' else .23 if kind in ('sn','crash','tom') else .14)
    bglobal=0
    for sec,num in tr['shape']:
        hook=sec in ('b','b2');light=sec in ('in','break','out')
        for barno in range(num):
            st=bglobal*bar
            # bar grid changes harmony twice as slowly in verses; chorus opens on a contrasting inversion.
            ii=((barno if hook else barno//2)+(2 if hook else 0))%4
            if sec=='out':ii=0 if barno>=num-2 else barno%4
            if sec=='break':ii=[1,1,2,3][barno%4]
            root,notes=tr['harm'][ii];root+=tr['home']
            if light:
                chord(notes,root+12,'rhodes' if kit==2 else 'keys' if kit==1 else 'string',st,bar*(.96 if not kit==2 else .8),.115 if sec!='break' else .16,rv=.27)
                if sec=='break' or barno<2 and sec=='in':
                    chord((0,7),root,'string',st,bar*1.03,.115,rv=.23)
            else:
                chord(notes,root+12,'string',st,bar*.98,.077 if hook else .052,rv=.23)
                if kit in (0,2):
                    for z in ([.52,1.54,2.52,3.54] if kit==0 else [.72,2.28,3.56]):
                        chord((0,notes[1],7),root+12,'rhodes' if kit==2 else 'guitar',st+beat*z,beat*(.47 if hook else .3),.084,rv=.21)
                elif kit==1:
                    for z in (0,1.0,2.52,3.03):
                        chord((0,7,12),root+12,'guitar',st+beat*z,beat*(.73 if hook else .39),.142,spread=.53,rv=.19)
                else:
                    for j in range(8):
                        p=[0,7,12,notes[1]+12,7,12,14,7][j]
                        place(instr('arp',root+12+p,beat*.44,kit),st+j*beat/2,.100 if hook else .074,-.25 if j%2 else .25,.18)
            # Distinct groove per station track.
            if kit==0:bp=[(0,0),(.72,12),(1.5,7),(2,0),(2.76,12),(3.5,7)]
            elif kit==1:bp=[(j*.5,([0,0,7,0,0,12,10,7] if barno%2 else [0,0,0,7,0,0,5,7])[j]) for j in range(8)]
            elif kit==2:bp=[(0,0),(.76,7),(1.62,0),(2.54,0),(3.36,12)]
            else:bp=[(j*.5,[0,0,12,7,0,0,7,10 if ii!=2 else 5][j]) for j in range(8)]
            if sec=='in' and barno<2:bp=[]
            if sec=='break':bp=[(0,0),(2.80,7)] if barno>=2 else []
            if sec=='out' and barno==num-1:bp=[(0,0)]
            for j,(b,note) in enumerate(bp):
                dur=(.65 if kit==2 else .52 if j==0 else .44)*beat
                place(instr('bass',root+note,dur,kit),st+b*beat,.54*(.82 if j%2 else 1),0,.022)
            drums=[]
            if not (sec=='in' and barno<2 or sec=='break' and barno<2 or sec=='out' and barno>=num-2):
                kicks=([0,1,2,3] if kit==0 else [0,1.5,2.52] if kit==1 else [0,.76,2.52,3.71] if kit==2 else [0,1.52,2,2.77])
                for b in kicks:drums.append((b,'kick',.84))
                for b in ([2] if kit==2 else [1,3]):drums.append((b,'sn',.55))
                for j in range(8):
                    if kit==2 and j in (2,7):continue
                    drums.append((j/2+(.044 if kit==2 and j%2 else .002),'open' if hook and j in (3,7) else 'ride' if kit==1 and hook else 'hat',(.33 if j%2 else .23)*(.8 if light else 1)))
                if kit==2:drums.extend([(.34,'tick',.2),(1.51,'rim',.24),(2.81,'sn',.17),(3.24,'tick',.28)])
                if barno%4==3:
                    drums.extend([(3.25,'tom',.23),(3.52,'sn',.21),(3.74,'tom',.28)])
                if hook and barno%4==0:drums.append((0,'crash',.35))
            if sec=='break' and barno<2:drums=[(1.51,'rim',.23),(3.52,'tick',.23)]
            beatset(drums,st)
            if sec not in ('in','out') or barno in (1,2):
                melody=tr['mb' if hook else 'ma']
                for j,(b,m,beats) in enumerate(melody):
                    if sec=='break' and j not in (0,2):continue
                    if sec in ('in','out') and j>1:continue
                    if barno%4==3 and j==len(melody)-1:m=12+notes[1]
                    patch=['synth','leadg','rhodes','synth'][kit] if not light else 'keys'
                    n=root+12+m+(12 if hook and kit==3 and barno%4==2 else 0)
                    g=.235 if hook else .185 if not light else .111
                    q=instr(patch,n,beat*beats+.065,kit)
                    place(q,st+b*beat,g,.06,.24)
                    if kit in (0,2,3):
                        place(q,st+(b+.75)*beat,g*.15,-.34,.1)
                        if kit==2:place(q,st+(b+1.5)*beat,g*.087,.46,.12)
                    if hook and sec=='b2' and j in (0,3) and kit!=2:
                        place(instr('string',n+7,beat*beats+.08,kit),st+b*beat+.009,.064,-.15,.22)
            if sec=='out' and barno==num-1:
                chord((0,7,12,notes[1]+12),root+12,'keys' if kit!=1 else 'guitar',st,1.83,.16,rv=.30)
            bglobal+=1
    # Stereo early reflections and small chamber tail; always retain a centred dry lead and bass.
    for j,(dl,amp) in enumerate([(.041,.47),(.074,.36),(.123,.27),(.179,.23),(.257,.17),(.341,.139),(.537,.074),(.681,.045)]):
        k=round(dl*SR);mix[k:]+=send[:-k,::-1 if j%2 else 1]*amp
    del send
    mix=signal.sosfilt(signal.butter(2,27,fs=SR,btype='high',output='sos'),mix,axis=0).astype(np.float32)
    # Program-dependent mild drive rather than brickwall flattening; leave clean master headroom.
    mix=np.tanh(1.17*mix); mix*=.90/np.max(np.abs(mix))
    fade=round(1.10*SR);mix[-fade:]*=smooth(np.linspace(1,0,fade))[:,None]
    return np.round(mix*32767).astype('<i2')
def run():
    template=next(iter(sorted(PATH.glob('*.mp3.meta')))).read_text('utf-8-sig')
    for tr in TRACKS:
        nm=tr['name'];p=PATH/(nm+'.wav');m=Path(str(p)+'.meta');g=hashlib.md5((GUID_NS+nm).encode()).hexdigest()
        if p.exists():assert m.exists() and ('guid: '+g) in m.read_text('utf-8-sig')
        y=render(tr);wavfile.write(p,SR,y)
        if not m.exists():
            a=re.sub(r'(?m)^guid: (\w+)', 'guid: '+g, template,count=1)
            a=re.sub(r'(?m)^(\s*)loadType: \d+',r'\g<1>loadType: 2',a)
            a=re.sub(r'(?m)^(\s*)sampleRateSetting: \d+',r'\g<1>sampleRateSetting: 0',a)
            a=a.replace('sampleRateOverride: 22050','sampleRateOverride: 44100').replace('loadInBackground: 0','loadInBackground: 1')
            m.write_text(a,encoding='utf-8',newline='\n')
        print(nm, tr['style'], tr['bpm'], 'BPM', round(len(y)/SR,2),'sec', 'peak',float(np.abs(y.astype(float)).max())/32768,g, flush=True)
if __name__=='__main__':run()
