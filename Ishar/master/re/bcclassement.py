exec(open("/tmp/bc/test45.py").read().split("d=open(")[0])
from collections import Counter
d=open("/home/jpeloille/RiderProjects/Ishar/Ishar/master/re/out/io/MAIN.IO","rb").read()

AMB={op for op in range(256)
     if (len(RES[str(op)]["operandes"])!=1 or len(RES[str(op)]["octets_directs"])!=1)
     and op not in STR_OPS and RES[str(op)]["handler"]!=INVAL}
print(f"{len(AMB)} opcodes ambigus dans la table corrigee\n")

bloque=Counter()          # opcode qui provoque l'abandon
def sonde(p,maxi=3000):
    n=0
    while p<len(d) and n<maxi:
        op=d[p]
        if op in AMB: bloque[op]+=1; return
        try: np_,_=instr(d,p,True)
        except (Desync,IndexError,RecursionError): return
        if np_<=p: return
        p=np_; n+=1

for e in range(0,0x5400,2): sonde(e)

tot=sum(bloque.values())
print(f"{tot} abandons imputes, {len(bloque)} opcodes distincts en cause\n")
print(f"  {'op':<4} {'abandons':>9} {'part':>7}  {'cumul':>7}  {'gestionnaire':<14} {'operandes':<12} {'octets directs'}")
cum=0
for op,c in bloque.most_common(18):
    r=RES[str(op)]; cum+=c
    fo=" ou ".join(map(str,r["operandes"])); fd=" ou ".join(map(str,r["octets_directs"]))
    print(f"  {op:02X}   {c:>9} {100*c/tot:>6.1f}% {100*cum/tot:>7.1f}%  IMG:{r['handler']:04X}       {fo:<12} {fd}")
