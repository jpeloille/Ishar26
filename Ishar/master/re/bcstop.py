exec(open("/tmp/bc/test46.py").read().split("d=open(")[0])
from collections import Counter
d=open("/home/jpeloille/RiderProjects/Ishar/Ishar/master/re/out/io/MAIN.IO","rb").read()

def trace(p,maxi=20000):
    n=0; hist=[]
    while p<len(d) and n<maxi:
        op=d[p]
        try: np_,t=instr(d,p,True)
        except Desync as e: return n,p,op,str(e),hist
        except (IndexError,RecursionError) as e: return n,p,op,type(e).__name__,hist
        if np_<=p: return n,p,op,"surplace",hist
        hist.append((p,t)); p=np_; n+=1
    return n,p,None,"fin",hist

n,p,op,msg,hist = trace(0x12C6)
print(f"meilleure execution : {n} instructions, arret a {p:#06x}")
print(f"  opcode fautif : {op:02X}   cause : {msg}")
print(f"  contexte : {d[max(0,p-8):p+8].hex(' ')}")
print(f"  8 dernieres instructions :")
for a,t in hist[-8:]: print(f"    {a:#06x}  {t}")
print()
# ce qui arrete les 30 meilleures executions
c=Counter()
for e in range(0,0x5400,2):
    n,p,op,msg,_=trace(e,maxi=20000)
    if n>=50: c[(op,msg.split()[0])]+=1
print("  opcodes qui arretent les executions de >= 50 instructions :")
for (op,r),k in c.most_common(10):
    o=f"{op:02X}" if op is not None else "--"
    print(f"    {o}  {r:<14} {k:>4} fois")
