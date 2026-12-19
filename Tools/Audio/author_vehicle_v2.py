"""Reproducible, original procedural vehicle Foley for the Fryazino chase.
No external recordings, samples, downloads or synthesizer plug-ins. Python 3, numpy, scipy.
Run from any directory. Existing asset GUIDs are never changed.
"""
from pathlib import Path
import re, uuid, wave
import numpy as np
from scipy import signal

ROOT = Path(__file__).resolve().parents[2]
V = ROOT / 'Assets/Content/Sound/Generated/Vehicle'
S = 44100
rng = np.random.default_rng(20261219)
TAU = np.pi * 2
manifest = []

def shape(x, knots):
    return np.interp(x, *np.asarray(knots, dtype=float).T)

def noise(n, knots):
    """Band-limited periodic excitation, with no fade-to-silence at the seam."""
    f = np.fft.rfftfreq(n, 1/S)
    z = np.fft.rfft(rng.standard_normal(n))
    w = np.interp(f, *np.asarray(knots, dtype=float).T, left=0, right=0)
    y = np.fft.irfft(z*w, n)
    return y / max(np.std(y), 1e-8)

def bp(n, lo, hi):
    return noise(n, [(0,0),(lo*.6,0),(lo,1),(hi,1),(hi*1.5,0),(S*.5,0)])

def reson(x, freq, q):
    n=len(x);f=np.fft.rfftfreq(n,1/S)
    # Damped cavity velocity transfer; complex phase keeps a real attack and ringout.
    z=f/freq
    H=(1j*z/q)/(1-z*z+1j*z/q)
    return np.fft.irfft(np.fft.rfft(x)*H,n)

def low(x, cutoff):
    f=np.fft.rfftfreq(len(x),1/S)
    return np.fft.irfft(np.fft.rfft(x)/(1+(f/cutoff)**4),len(x))

def scatter(n, at, amps):
    z=np.zeros(n)
    idx=np.floor(at).astype(int); frac=at-idx
    np.add.at(z,idx % n,amps*(1-frac));np.add.at(z,(idx+1) % n,amps*frac)
    return z

def periodic_tail(n, rate, ms, freq, spread):
    amp=rng.lognormal(-.3,.55,rate)
    out=scatter(n,rng.uniform(0,n,rate),amp*rng.choice([-1,1],size=rate))
    k=np.arange(int(S*ms*.001))/S
    grain=(1-np.exp(-k*2600))*np.exp(-k*7200/ms)
    kernel=grain*(np.sin(TAU*freq*k)+.33*np.sin(TAU*(freq+spread)*k))
    return np.fft.irfft(np.fft.rfft(out)*np.fft.rfft(kernel,n),n)

def export(name, x, db, loop=True):
    path=(V/name).resolve()
    assert path.is_relative_to(V.parent) and path.suffix=='.wav'
    x=np.asarray(x,float); x=x-np.mean(x); x*=10**(db/20)/max(np.std(x),1e-8)
    x=.91*np.tanh(x/.91)
    if not loop:
        x[:65]*=np.linspace(0,1,65); x[-300:]*=np.linspace(1,0,300)
    # On a circular signal, choose the quietest boundary in the first 30 ms.
    # This never inserts a pause into an engine or surface loop.
    if loop:
        i=np.arange(1,min(1300,len(x)//20))
        j=i[np.argmin(np.abs(x[i])+.8*np.abs(x[i]-x[i-1]))]
        x=np.roll(x,-j)
    pcm=np.rint(x*32767).astype('<i2')
    with wave.open(str(path),'wb') as w:
        w.setparams((1,2,S,0,'NONE','not compressed'));w.writeframes(pcm.tobytes())
    met=Path(str(path)+'.meta')
    if not met.exists():
        t=(V/'Engine_Idle.wav.meta').read_text('utf-8-sig')
        g=uuid.uuid5(uuid.NAMESPACE_URL,'fryazino/vehicle-audio/v2/'+name).hex
        met.write_text(re.sub(r'^guid: [0-9a-f]+','guid: '+g,t,count=1,flags=re.M),encoding='utf-8')
    manifest.append((name,len(x)/S,20*np.log10(np.std(x)),20*np.log10(max(abs(x))),int(abs(int(pcm[0])-int(pcm[-1])))))

def motor(rpm, cyl, type_, coast=False):
    cycles=max(24,round(3.9*rpm/120)); n=round(S*cycles*120/rpm)
    t=np.arange(n)/S; rev=t*(cycles/(n/S))*2
    p=np.arange(cycles*cyl); c=p%cyl; ci=p//cyl
    banks={8:[0,1,0,1,1,0,1,0],6:[0,1,0,1,0,1],4:[0,1,0,1]}[cyl]
    bass,throat,body,air,metal={'v8':(76,218,520,1300,2550),'sedan':(119,315,750,1540,3060),'uaz':(87,263,655,1750,3120),'ural':(66,156,380,970,1970),'boss':(62,183,455,1040,2180)}[type_]
    # Two banks crossing at the collector, slightly unequal timing and runner length.
    irregular=.064 if rpm<1100 else .024
    at=(p+irregular*(np.sin(2*np.pi*ci/cycles*7)+rng.normal(0,.35,len(c))))*n/len(p)
    ans=np.zeros(n)
    shake=np.zeros(n)
    v=(rpm-800)/4800
    for b in (0,1):
        ids=np.asarray(banks)[c]==b; offs=np.arange(cyl)*2.3999
        amp=(.94+.14*np.sin(offs[c])+.075*np.cos(2*np.pi*ci/cycles*4+offs[c])+.045*rng.standard_normal(len(c)))*(.69 if b else 1)
        if coast: amp*=np.where((p+2)%7==0,.82,1)
        dry=scatter(n,at[ids]+(37 if b else 0),amp[ids])
        # Unequal pipe lengths: two early reflections for each bank, first one inverted.
        early=dry-.26*np.roll(dry,round(S*(.0032+b*.0009)))+.17*np.roll(dry,round(S*.0077))
        k=np.arange(round(S*.025))/S
        kernel=(np.exp(-k*(720+v*180))-np.exp(-k*(3400+v*650)))
        pressure=np.fft.irfft(np.fft.rfft(early)*np.fft.rfft(kernel,n),n)
        ans+=(.68*pressure+ .54*reson(pressure,bass*(1+.07*b),2.1)+.72*reson(pressure,throat*(1+.08*b),2.9)
             +.42*reson(pressure,body*(1-.05*b),2.6)+.25*reson(pressure,air,2.4))
        shake+=pressure
    ans=ans/max(np.std(ans),1e-8)
    env=np.abs(shake); env=np.clip(env/(np.mean(env)+1e-6),0,3)
    # Intake and mechanical broadband energy opens with cylinder load, not just pitch.
    airpart=bp(n,500,1650+1000*max(v,0))*env*.105
    rasp=bp(n,1450,3800)*env*(.050 if not coast else .019)
    rumble=bp(n,36,95)*(.18 if rpm<1600 else .055)
    valve=.095*np.sin(TAU*(rev+.014*np.sin(TAU*3*t/(n/S))))+.035*np.sin(TAU*rev*2.5)
    diesel=(.27*reson(env,metal,4)/max(np.std(reson(env,metal,4)),1e-8)) if type_ in ('ural','boss') else 0.
    ans=.84*np.tanh(ans*(1.15 if not coast else .87)) + (.6 if coast else 1.0)*airpart + rasp + rumble + valve + diesel
    if coast: ans=low(ans,1800)+.07*bp(n,100,460)*np.clip(env,.25,1)
    return ans

def author_vehicle():
    for band,rpm in [('Idle',820),('Low',1900),('Mid',3400),('High',5400)]:
        export('Engine_'+band+'.wav',motor(rpm,8,'v8'),-17.5)
        export('Coast_'+band+'.wav',motor(rpm,8,'v8',True),-19.0)
    for name,rpm,cyl,key in [('../EnemyEngine.wav',1750,4,'sedan'),('Pursuit_Uaz.wav',1430,4,'uaz'),('Pursuit_Ural.wav',1120,8,'ural'),('Pursuit_Boss.wav',1350,8,'boss')]:
        export(name,motor(rpm,cyl,key),-19.)

    n=round(4.5*S); u=np.arange(n)/n
    road=.47*bp(n,83,320)+.32*bp(n,700,1400)+.17*bp(n,1500,3500)
    road*=.88+.09*np.sin(TAU*u*8)+.06*np.sin(TAU*u*19)
    road+=.12*np.sin(TAU*u*405)*(.6+.13*np.sin(TAU*u*12))
    export('Tyre_Road.wav',road,-23.)
    ch=periodic_tail(n,430,23,2000,1100); th=periodic_tail(n,150,46,360,235)
    export('Tyre_Gravel.wav',.5*bp(n,270,1200)+.5*ch/(np.std(ch)+1e-9)+.34*th/(np.std(th)+1e-9),-22.6)
    grass=bp(n,400,1650)*(.62+.26*np.sin(TAU*u*13+.8*np.sin(TAU*u*2)))+.38*bp(n,62,220)
    export('Tyre_Grass.wav',grass,-23.8)
    wet=.85*bp(n,2100,6350)+.3*bp(n,530,1550);wet*=.74+.12*np.sin(TAU*u*5)+.07*np.sin(TAU*u*17)
    export('Tyre_Wet.wav',wet,-23.)
    scrub=.5*bp(n,650,2100)+.35*bp(n,150,590)
    rub=np.sin(TAU*(u*2018+1.6*np.sin(TAU*u*3)+.36*np.sin(TAU*u*23)))
    scrub+=.22*rub*(.7+.3*np.sin(TAU*u*12));export('Tyre_Scrub.wav',scrub,-23.)
    c=.57*np.sin(TAU*(u*3232+3.1*np.sin(TAU*u*3)+.38*np.sin(TAU*u*25)))
    c+=.30*np.sin(TAU*(u*4439+5.9*np.sin(TAU*u*4+.6)+.46*np.sin(TAU*u*19)))
    c+=.21*np.sin(TAU*(u*5213+4.4*np.sin(TAU*u*6-.8)))+.44*bp(n,490,1970)
    export('Tyre_Skid.wav',c,-22.5)
    wind=bp(n,64,270)*.58+bp(n,410,1710)*.39+bp(n,1950,5100)*.08
    wind*=.9+.09*np.sin(TAU*3*u)+.07*np.sin(TAU*5*u)
    export('Wind_Rush.wav',wind,-23.4)
    for i in range(2):
        k=np.arange(round(S*.42))/S; n=len(k)
        kick=np.sin(TAU*(68*k+2.35*(1-np.exp(-k*31))))*np.exp(-k*33)
        latch=np.sin(TAU*(470+i*63)*k)*np.exp(-k*124)+.4*bp(n,1150,4000)*np.exp(-k*112)
        rebound=np.roll(latch,int(S*(.061+i*.006)))
        export('GearShift_'+str(i)+'.wav',.82*kick+.46*latch+.25*rebound,-24,False)
    for i in range(4):
        k=np.arange(round(S*(.46+.04*i)))/S; n=len(k)
        th=np.sin(TAU*(58*k+1.77*(1-np.exp(-k*47))))*np.exp(-k*24)
        fuzz=np.tanh(bp(n,115,1050)*1.8)*np.exp(-k*(37+2*i))
        mouth=bp(n,900,4500)*np.exp(-k*93)
        tail=bp(n,210,680)*np.exp(-k*16)
        export('Backfire_'+str(i)+'.wav',th*.73+fuzz*.72+mouth*.38+tail*.19,-23,False)
    # One contact event combines a tire slap, spring-seat thud, body cavity and a delayed return.
    # Three takes vary timing/damping rather than transposing the same recording.
    for i in range(3):
        k=np.arange(round(S*(.65+.08*i)))/S; n=len(k)
        slap=bp(n,210,2200)*np.exp(-k*(110-9*i))*(1-np.exp(-k*1200))
        compression=(1-np.exp(-k*195))*np.exp(-k*(21.+2*i))
        hull=(np.sin(TAU*(65+4*i)*k+1.3*(1-np.exp(-k*35)))+.29*np.sin(TAU*(111+4*i)*k)) * compression
        k2=np.maximum(0,k-(.105+.022*i))
        r=.25*(1-np.exp(-k2*330))*np.exp(-k2*38)*(np.sin(TAU*(155-12*i)*k2)+.4*bp(n,250,1150))
        cl=.11*bp(n,600,2700)*np.exp(-k2*21)*(1-np.exp(-k2*240))
        export('Suspension_Set_'+str(i)+'.wav',slap*.52+hull+r+cl,-22.3,False)


def booster_and_contact():
    # Keep both loops stationary at their own timescale. The game controls engagement;
    # neither clip fakes a rise/fall once per loop.
    global rng
    rng = np.random.default_rng(20261222)
    n=round(S*4.85); u=np.arange(n)/n
    speed=.94+.055*np.sin(TAU*(u*7+.1))+.045*np.sin(TAU*(u*11-.8))
    air=bp(n,680,1880); hiss=bp(n,2460,5480)
    turb=(.68*air+.28*hiss)*speed
    breath=bp(n,145,440)*(.78+.14*np.sin(TAU*u*17)+.08*np.sin(TAU*u*43))
    ripple=.018*np.sin(TAU*(u*179+1.4*np.sin(TAU*u*2)))+.035*bp(n,60,130)
    whistle=np.sin(TAU*(u*4465+3.1*np.sin(TAU*u*3)+.8*np.sin(TAU*u*11)))
    whistle*=.125*(.77+.24*np.sin(TAU*u*9))
    # Gas-like broadband rush; whistle stays well below the body and is never the signal alone.
    valve=reson(turb,1140,3.8)*.21
    export('../Nitro.wav', .59*turb+.36*breath+whistle+ripple+valve, -20.6)

    n=round(S*5.25); u=np.arange(n)/n
    pressure=.91+.105*np.sin(TAU*(u*7+.16))+.10*np.sin(TAU*(u*13-.3))+.044*np.sin(TAU*u*31)
    buzz=bp(n,112,380)*.40+bp(n,560,1750)*.26
    grain=periodic_tail(n,642,14,1870,645)
    clack=periodic_tail(n,67,48,575,795)
    chatter=periodic_tail(n,165,25,940,1020)
    normalize=lambda x:x/max(np.std(x),1e-8)
    grit=pressure*(.55*normalize(grain)+.38*normalize(chatter)+.38*buzz)+.19*normalize(clack)
    shell=reson(grit,780,3.4)*.24+reson(grit,1390,4.1)*.15
    contact=pressure**1.65*(.2+.22*np.square(np.sin(TAU*u*15)))
    ring=contact*(.23*np.sin(TAU*(u*5414+4.0*np.sin(TAU*u*6)+.76*np.sin(TAU*u*44)))+
                   .13*np.sin(TAU*(u*7289+6.6*np.sin(TAU*u*5+.9))))
    export('Scrape.wav', np.tanh(grit*.88)+shell+ring, -23.6)

if __name__ == '__main__':
    import sys
    if sys.argv[1:] not in ([], ['--booster-contact-only']):
        raise SystemExit('usage: author_vehicle_v2.py [--booster-contact-only]')
    if not sys.argv[1:]:
        author_vehicle()
    booster_and_contact()
    for row in manifest:
        print('%-23s %5.2fs  RMS %5.1f dBFS   peak %5.1f dBFS   boundary %d/32768'%row)
