"""Сверяет правку на месте с полной сборкой на случайных патчах. python3 Fuzz.py КУДА ЧИСЛО"""
import sys,os,random
sys.argv,A=[sys.argv[0],sys.argv[1]],sys.argv
src=open(os.path.dirname(os.path.abspath(__file__))+'/make.py').read();src=src[src.index('def lay'):src.index('R=lambda')]
import struct,zlib;exec(src);T=A[1];os.makedirs(T,exist_ok=True)
def raw(l):return bytes(random.getrandbits(3) for _ in range(l))
def one(plan,S,A):
    segs=b'';ops=b'';pool=b'';prev=0;ep=0;n=0
    for k,l,so,sl,rs in plan:
        n+=1;segs+=bytes([k])+var(l)
        if k==3:continue
        segs+=zig(so-prev);prev=so+sl
        if k==0:continue
        segs+=var(sl);es=0
        for t,v in rs:
            if t=='L':
                q=pool.find(v)if random.random()<.5 else -1
                if q<0:q=len(pool);pool+=v
                cut=random.randint(1,len(v))  # одинаковые данные, разная нарезка
                for o,m in((q,cut),(q+cut,len(v)-cut)):
                    if m:ops+=var(m*2+1)+zig(o-ep);ep=o+m
            else:ops+=var(v[1]*2)+zig(v[0]-es);es=v[0]+v[1]
    return ykd(len(S),sum(p[1] for p in plan),segs,ops,pool,n)
def runs(n,sl):
    r=[]
    while n:
        m=min(n,random.randint(1,300000 if n>300000 else 400));n-=m
        if random.random()<.5 and m<=sl:r.append(('S',(random.randint(0,sl-m),m)))
        else:r.append(('L',raw(m)))
    return r
for c in range(int(A[2])):
    random.seed(c);pre=raw(256);blob,_=lay(raw(4000),pre);S=raw(9000)+blob+raw(9000);P=[]
    for _ in range(random.randint(2,9)):
        k=random.choice([0,1,2,3])
        if k==0:l=random.randint(1,8000);P.append((0,l,random.randint(0,len(S)-l),l,None))
        elif k==3:P.append((3,random.randint(1,9000),0,0,None))
        else:
            l=random.choice([random.randint(1,3000),random.randint(100000,400000)]);so,sl,u=(9000,len(blob),4256) if k==2 else (random.randint(0,5000),4000,4000);P.append((k,l,so,sl,runs(l,u)))
    Q=[]
    for p in P:
        x=random.random()
        if p[4] and x<.6:
            rs=list(p[4])
            for _ in range(random.randint(1,3)):
                i=random.randrange(len(rs));t,v=rs[i]
                if t=='L':
                    b=bytearray(v);b[random.randrange(len(b))]^=1;rs[i]=(t,bytes(b))
                else:rs[i]=('L',raw(v[1]))
            p=p[:4]+(rs,)
        elif x>.95:continue
        elif p[0]==3 and x<.3:p=(3,p[1]+random.randint(1,50),0,0,None)
        Q.append(p)
    Q=Q or P;open(f'{T}/{c}.src','wb').write(S);open(f'{T}/{c}.a','wb').write(one(P,S,A));open(f'{T}/{c}.b','wb').write(one(Q,S,A))
