exec(open("/tmp/bc/test46.py").read().split("d=open(")[0])
d=open("/home/jpeloille/RiderProjects/Ishar/Ishar/master/re/out/io/MAIN.IO","rb").read()

def instr3(dd,p):
    op=dd[p]; p+=1
    r=RES[str(op)]
    if r["handler"]==INVAL: return p,"nop"
    if op in STR_OPS:
        av,ap=STR_OPS[op]
        if op==0x70 and p<len(dd) and dd[p]==0xFF: return p+1,"op_70 <ff>"
        p+=av
        f=dd.find(b"\0",p)
        if f<0: raise Desync("chaine")
        return f+1+ap, f'op_{op:02X} "{dd[p:f].decode("latin-1","replace")}"'
    # opcode 2E : 1 operande, puis un octet de compte, ALIGNEMENT sur mot pair,
    # puis (compte+1) entrees de 4 octets.  IMG:05742 `test si,1 / je / inc si`,
    # IMG:0574F `add si,4`, IMG:0573F `inc ax`.
    if op == 0x2E:
        p = operande(dd,p)
        n = dd[p]; p += 1
        if p & 1: p += 1                 # <<< alignement, statiquement decidable
        p += 4 * (n + 1)
        return p, f"op_2E <{n+1} entrees>"
    if len(r["operandes"])!=1 or len(r["octets_directs"])!=1:
        raise Desync(f"conditionnel {op:#04x}")
    p+=r["octets_directs"][0]
    for _ in range(r["operandes"][0]): p=operande(dd,p)
    return p,f"op_{op:02X}"

def suite3(dd,p,maxi=100000):
    n=0
    while p<len(dd) and n<maxi:
        try: np_,_=instr3(dd,p)
        except (Desync,IndexError,RecursionError): break
        if np_<=p: break
        p=np_; n+=1
    return n

best=(0,0); tot=0; ok=0
for e in range(0,0x5400,2):
    n=suite3(d,e,maxi=20000); tot+=n
    if n>=100: ok+=1
    if n>best[0]: best=(n,e)
print(f"  avec l'alignement et la table de l'opcode 2E :")
print(f"    record : {best[0]} instructions depuis {best[1]:#06x}")
print(f"    total  : {tot}")
print(f"    entrees >= 100 instructions : {ok}")
print()
print("  rappel : 44 (dossier)  ->  128 (table corrigee)  ->  ci-dessus")
