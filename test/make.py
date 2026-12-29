"""Синтетическая игра и сборки перевода для проверки лаунчера. python3 make.py КУДА [--big]"""
import os,sys,json,hashlib,struct,zlib,zipfile,random,subprocess,shutil
T=sys.argv[1];big='--big' in sys.argv;random.seed(7);shutil.rmtree(T,ignore_errors=True);G=T+'/game/';os.makedirs(G)
O=json.load(open(os.path.dirname(os.path.abspath(__file__))+'/../src/games/y12.json'));sha=lambda b:hashlib.sha256(b).hexdigest()
def fsha(p):
    h=hashlib.sha256()
    with open(p,'rb') as f:
        while b:=f.read(1<<22):h.update(b)
    return h.hexdigest()
def sample(p,n):
    if n<1<<26:return {}
    h=hashlib.sha256()
    with open(p,'rb') as f:
        for i in range(64):f.seek((n-(1<<18))//63*i);h.update(f.read(1<<18))
    return {'sample':h.hexdigest()}
def sfo(id,title):
    kv=[('TITLE',title.encode()+b'\0'),('TITLE_ID',id.encode()+b'\0')];k=d=e=b''
    for a,v in kv:e+=struct.pack('<HHIII',len(k),0x204,len(v),len(v),len(d));k+=a.encode()+b'\0';d+=v
    n=20+len(e);return struct.pack('<4sIIII',b'\0PSF',0x101,n,n+len(k),2)+e+k+d
def lay(lits,pre):  # CRILAYLA из одних литералов
    bits=''.join('0'+format(x,'08b') for x in lits);bits+='0'*(-len(bits)%8);z=bytes(int(bits[i:i+8],2) for i in range(0,len(bits),8))[::-1]
    return b'CRILAYLA'+struct.pack('<II',len(lits),len(z))+z+pre, struct.pack('<III',len(lits),len(z),0)+pre+b''.join(struct.pack('<I',x) for x in lits)
def var(v):
    r=b''
    while v>127:r+=bytes([v&127|128]);v>>=7
    return r+bytes([v])
zig=lambda v:var(v*2 if v>=0 else -v*2-1)
def sec(b):z=zlib.compressobj(9,8,-15);q=z.compress(b)+z.flush();return struct.pack('<QQ',len(b),len(q))+q
def ykd(srcsize,dst,segs,ops,pool,n):return b'YKD1'+struct.pack('<QQI',srcsize,dst,n)+sec(segs)+sec(ops)+sec(pool)
R=lambda n:bytes(random.getrandbits(8) for _ in range(n))
pre=R(256);A,At=lay(R(3000),pre);files={}
for f in O['files']:
    p=G+f['path'];os.makedirs(os.path.dirname(p),exist_ok=True);n=os.path.basename(p)
    b=sfo('BLJM60471','Test Game') if n=='PARAM.SFO' else R(5000)+A+R(3000) if n=='Ogre2_Inst.cpk' else R(random.randint(1000,60000));open(p,'wb').write(b)
    if n=='Ogre1_Inst.cpk' and big:
        with open(p,'r+b') as q:q.seek(4600<<20);q.write(R(9999))
    f['size']=os.path.getsize(p);f['sha256']=fsha(p);f.pop('sample',None);f.update(sample(p,f['size']))
json.dump(O,open(T+'/original.json','w'))
iso=lambda d,o:subprocess.run(['xorriso','-as','mkisofs','-quiet','-iso-level','3','-o',o,d],check=True,stderr=subprocess.DEVNULL)
iso(G,T+'/game.iso')
def build(ch,name,seed,changes):
    random.seed(seed);ms=[];z=zipfile.ZipFile(f'{T}/{name}','w',zipfile.ZIP_DEFLATED);q='Yakuza_1_2_HD_RU/'
    for f in O['files']:
        p=G+f['path'];n=os.path.basename(p);m=dict(path=f['path'],source_size=f['size'],source_sha256=f['sha256'],target_size=f['size'],target_sha256=f['sha256'],delta=None,delta_sha256=None)
        if n in changes:
            if n=='Ogre2_Inst.cpk': # виды 0,4,3,1
                s=open(p,'rb').read();B,Bt=lay(R(3500),pre);t=s[:5000]+B+bytes(777)+s[5000+len(A):][:1000]+b'new'
                # 268 байт заголовка из пула, затем остальное из пула
                segs=b'\0'+var(5000)+zig(0) + b'\4'+var(len(B))+zig(0)+var(len(A))+var(len(Bt)) + b'\3'+var(777) + b'\1'+var(1003)+zig(0)+var(3000)
                ops=var(12*2+1)+zig(0)+var(256*2)+zig(12)+var((len(Bt)-268)*2+1)+zig(0) + var(1000*2)+zig(0)+var(3*2+1)+zig(0)
                d=ykd(f['size'],len(t),segs,ops,Bt[:12]+Bt[268:]+b'new',4);h=sha(t);sz=len(t)
            else: # вид 1 в начале, вид 0 до конца
                s=R(500);d=ykd(f['size'],f['size'],b'\1'+var(500)+zig(0)+var(500)+b'\0'+var(f['size']-500)+zig(0),var(1001)+zig(0),s,2);sz=f['size'];x=hashlib.sha256(s)
                with open(p,'rb') as g:
                    g.seek(500)
                    while b:=g.read(1<<22):x.update(b)
                h=x.hexdigest()
            m.update(target_size=sz,target_sha256=h,delta='delta/'+n+'.ykd',delta_sha256=sha(d));z.writestr(q+m['delta'],d)
        ms.append(m)
    z.writestr(q+'manifest.json',json.dumps(dict(format='yakuza-hd-ru-entry-v2',game_id='BLJM60471',files=ms)));z.close()
    d=f'{T}/builds/{ch}/';shutil.rmtree(d,ignore_errors=True)
def put(ch,name):
    d=f'{T}/builds/{ch}/';os.makedirs(d,exist_ok=True);shutil.copy(f'{T}/{name}',d);open(d+'SHA256.txt','w').write(sha(open(d+name,'rb').read())+'  '+name+'\n')
build('beta','Yakuza_20270101.zip',1,['Ogre2_Inst.cpk','Ogre1_Inst.cpk','ICON0.PNG']);put('beta','Yakuza_20270101.zip')
build('nightly','Yakuza_20270102_2.zip',2,['Ogre2_Inst.cpk','Ogre1_Inst.cpk','ICON0.PNG']);put('nightly','Yakuza_20270102_2.zip')
# неподходящие образы
def variant(name,edit):
    d=T+'/v/'+name;shutil.copytree(G,d,ignore=shutil.ignore_patterns('Ogre1_Inst.cpk') if big else None)
    if big:os.link(G+'PS3_GAME/USRDIR/Ogre1_Inst.cpk',d+'/PS3_GAME/USRDIR/Ogre1_Inst.cpk')
    edit(d+'/PS3_GAME/')
def w(p,b):open(p,'wb').write(b)
variant('other',lambda d:w(d+'PARAM.SFO',sfo('BLUS30000','Other Game')))
variant('patched',lambda d:w(d+'PARAM.SFO',sfo('BLJM60471','Patched')))
variant('missing',lambda d:os.remove(d+'USRDIR/OGRE2.self'))
def flip(d):
    p=d+'USRDIR/EBOOT.BIN';b=bytearray(open(p,'rb').read());b[77]^=1;w(p,b)
variant('flipped',flip)
os.makedirs(T+'/v/enc/PS3_GAME');w(T+'/v/enc/PS3_GAME/PARAM.SFO',R(1040));iso(T+'/v/enc',T+'/enc.iso')
os.makedirs(T+'/v/ps2');w(T+'/v/ps2/SYSTEM.CNF',b'BOOT2');iso(T+'/v/ps2',T+'/ps2.iso');w(T+'/junk.iso',R(99999))
b=open(T+'/game.iso','rb').read(300000);w(T+'/cut.iso',b)
