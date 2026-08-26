from capstone import *
exec(open("/tmp/bc/test46.py").read().split("d=open(")[0])
U=open("/home/jpeloille/RiderProjects/Ishar/Ishar/master/re/out/START.unpacked.bin","rb").read()
md2=Cs(CS_ARCH_X86,CS_MODE_16); md2.detail=True; md2.syntax=CS_OPT_SYNTAX_INTEL
wU=lambda o:U[o]|(U[o+1]<<8)
DEC={0x69A6,0x699E,0x69A9,0x69AB,0x69B5,0x69B8}
FINI={"ret","retf","iret"}

def analyse(a,budget=60):
    nby=rec=0; pc=a; vus=set()
    while budget>0:
        if pc in vus or not(0<=pc<len(U)): break
        i=next(iter(md2.disasm(U[pc:pc+16],pc)),None)
        if i is None: break
        vus.add(pc); budget-=1
        m,o=i.mnemonic,i.op_str
        if m=="lodsb": nby+=1
        elif m=="lodsw": nby+=2
        elif m=="inc" and o=="si": nby+=1
        direct=o.startswith("0x") and "," not in o
        t=int(o,16) if direct else None
        if m=="call" and t in DEC: rec+=1
        elif m=="jmp" and t in DEC: rec+=1; break
        elif m in FINI: break
        elif m=="jmp" and direct: pc=t; continue
        elif m=="jmp": break
        pc=i.address+i.size
    return nby,rec

# table etendue : modes 0x00..0x120, gestionnaires dans la zone des modes
MODE2={}; NULLE2=set()
for m in range(0x76,0x122,2):
    v=wU(0x01F2+m)
    if v==0 or not(0x6900 <= v < 0x7700): NULLE2.add(m); continue
    MODE2[m]=analyse(v)
MODE2.update(MODE)

print(f"modes valides : {len(MODE2)}  (§12 : 57)   nulles : {len(NULLE2)}")
MAXM=0x120

def operande2(dd,p,prof=0):
    if prof>32 or p>=len(dd): raise Desync("prof")
    m=dd[p]; p+=1
    if m&1 or m>MAXM or m in NULLE2 or m not in MODE2: raise Desync(f"mode {m:#04x}")
    rec,n=MODE2[m]
    if n=="str":
        f=dd.find(b"\0",p)
        if f<0: raise Desync("chaine")
        p=f+1
    else:
        if p+n>len(dd): raise Desync("tronque")
        p+=n
    for _ in range(rec): p=operande2(dd,p,prof+1)
    return p

def instr2(dd,p):
    op=dd[p]; p+=1
    r=RES[str(op)]
    if r["handler"]==INVAL: return p
    if op in STR_OPS:
        av,ap=STR_OPS[op]
        if op==0x70 and p<len(dd) and dd[p]==0xFF: return p+1
        p+=av; f=dd.find(b"\0",p)
        if f<0: raise Desync("chaine")
        return f+1+ap
    if op==0x2E:
        p=operande2(dd,p); n=dd[p]; p+=1
        if p&1: p+=1
        return p+4*(n+1)
    if len(r["operandes"])!=1 or len(r["octets_directs"])!=1: raise Desync("conditionnel")
    p+=r["octets_directs"][0]
    for _ in range(r["operandes"][0]): p=operande2(dd,p)
    return p

def suite2(dd,p,maxi=100000):
    n=0
    while p<len(dd) and n<maxi:
        try: np_=instr2(dd,p)
        except (Desync,IndexError,RecursionError): break
        if np_<=p: break
        p=np_; n+=1
    return n

d=open("/home/jpeloille/RiderProjects/Ishar/Ishar/master/re/out/io/MAIN.IO","rb").read()
best=(0,0); tot=0; ok=0
for e in range(0,0x5400,2):
    n=suite2(d,e,maxi=40000); tot+=n
    if n>=500: ok+=1
    if n>best[0]: best=(n,e)
print()
print(f"  record : {best[0]} instructions depuis {best[1]:#06x}")
print(f"  total  : {tot}")
print(f"  entrees decodant >= 500 instructions : {ok}")
print()
print("  rappel : 44 (dossier) -> 128 (table d'opcodes corrigee) -> ci-dessus")
