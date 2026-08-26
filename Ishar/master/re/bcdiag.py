exec(open("/tmp/bc/test45.py").read().split("d=open(")[0])
from collections import Counter
d=open("/home/jpeloille/RiderProjects/Ishar/Ishar/master/re/out/io/MAIN.IO","rb").read()

def suite_diag(dd,p,maxi=100000):
    n=0
    while p<len(dd) and n<maxi:
        try:
            np_,t=instr(dd,p,True)
        except Desync as e: return n,str(e).split()[0],str(e)
        except (IndexError,RecursionError) as e: return n,type(e).__name__,""
        if np_<=p: return n,"surplace",""
        p=np_; n+=1
    return n,"fin",""

for zone,lo,hi in (("zone de code (<0x5400)",0,0x5400),("zone de donnees (>0x5400)",0x5400,len(d)-4)):
    raisons=Counter(); best=(0,0,"")
    for e in range(lo,hi,2):
        n,r,msg=suite_diag(d,e,maxi=3000)
        raisons[r]+=1
        if n>best[0]: best=(n,e,msg)
    tot=sum(raisons.values())
    print(f"=== {zone} — {tot} points d'entree ===")
    for r,c in raisons.most_common():
        print(f"  {c:>6}  ({100*c/tot:4.1f} %)  {r}")
    print(f"  record : {best[0]} instructions depuis {best[1]:#06x}")
    print()
