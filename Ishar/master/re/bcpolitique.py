exec(open("/tmp/bc/test45.py").read().split("d=open(")[0])
d=open("/home/jpeloille/RiderProjects/Ishar/Ishar/master/re/out/io/MAIN.IO","rb").read()

def instr2(dd,p,pol):
    op=dd[p]; p+=1
    r=RES[str(op)]
    if r["handler"]==INVAL: return p
    if op in STR_OPS:
        av,ap=STR_OPS[op]
        if op==0x70 and p<len(dd) and dd[p]==0xFF: return p+1
        p+=av
        f=dd.find(b"\0",p)
        if f<0: raise Desync("chaine")
        return f+1+ap
    pick = max if pol=="max" else min
    p += pick(r["octets_directs"])
    for _ in range(pick(r["operandes"])): p=operande(dd,p)
    return p

def suite2(dd,p,pol,maxi=100000):
    n=0
    while p<len(dd) and n<maxi:
        try: np_=instr2(dd,p,pol)
        except (Desync,IndexError,RecursionError): break
        if np_<=p: break
        p=np_; n+=1
    return n

for pol in ("min","max"):
    best=(0,0); tot=0
    for e in range(0,0x5400,2):
        n=suite2(d,e,pol,maxi=5000); tot+=n
        if n>best[0]: best=(n,e)
    print(f"  politique « {pol} » : record {best[0]:>5} instructions depuis {best[1]:#06x}"
          f"   (total {tot})")
print()
print("  rappel — modele qui refuse les ambigus : record 44")
