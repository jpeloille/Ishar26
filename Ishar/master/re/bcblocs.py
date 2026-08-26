exec(open("/tmp/bc/test45.py").read().split("d=open(")[0])
d=open("/home/jpeloille/RiderProjects/Ishar/Ishar/master/re/out/io/MAIN.IO","rb").read()
N=len(d); w=lambda o: d[o]|(d[o+1]<<8)
print(f"MAIN.IO decompresse : {N} octets — balayage de toutes les bases de bloc\n")
res=[]
for b in range(0, N-16, 2):
    tot=0; det=[]
    for champ in (6,0x0A):
        o=b+champ
        if o+2>N: continue
        e=b+champ+w(o)
        if not (0 <= e < N): continue
        n,_,_=suite(d,e,True,maxi=3000)
        tot+=n; det.append((champ,e,n))
    if tot>=60: res.append((tot,b,det))
res.sort(reverse=True)
print(f"{len(res)} bases donnant >= 60 instructions au total\n")
print(f"  {'total':>6} {'base':>8}   entrees")
for tot,b,det in res[:20]:
    s=" ; ".join(f"+{c:02X}->{e:#06x}:{n}" for c,e,n in det)
    print(f"  {tot:>6} {b:#08x}   {s}")
