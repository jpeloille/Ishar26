#!/usr/bin/env python3
"""Test du modele corrige : 5 opcodes lisent une chaine en ligne dans le flux.

  45  IMG:2DBD  u16 puis chaine\0   -> call 78F9 (chargeur .IO, §7)
  70  IMG:637F  chaine\0 puis u16   -> jmp 1F97  (open, §7)   [sauf si [si]==0xFF]
  72  IMG:63AB  chaine\0 puis u16   -> call 20EA / close
  73  IMG:63BA  chaine\0            -> jmp 2120
  76  IMG:63F8  chaine\0            -> call 213F
"""
import json, sys
U = open("/home/jpeloille/RiderProjects/Ishar/Ishar/master/re/out/START.unpacked.bin","rb").read()
word = lambda o: U[o] | (U[o+1] << 8)
TBL = [word(0x24 + 2*i) for i in range(256)]
from collections import Counter
INVAL = Counter(TBL).most_common(1)[0][0]
RES = json.load(open("/home/jpeloille/RiderProjects/Ishar/Ishar/master/re/out/opcode_operands.json"))

MODE = {0x00:(0,1),0x02:(0,2),0x04:(0,"str"),0x06:(0,2),0x08:(0,2),0x0A:(0,2),
 0x0C:(0,2),0x0E:(0,2),0x10:(0,2),0x12:(0,1),0x14:(0,1),0x16:(0,1),0x18:(0,1),
 0x1A:(0,1),0x1C:(0,1),0x1E:(0,2),0x20:(0,2),0x22:(0,2),0x24:(0,2),0x26:(0,2),
 0x28:(0,2),0x2A:(0,4),0x2C:(0,4),0x2E:(0,4),0x30:(0,4),0x32:(0,4),0x34:(0,4),
 0x36:(0,0),0x38:(1,0),0x3A:(0,8),0x40:(0,0),
 **{m:(1,0) for m in range(0x42,0x60,2)}, 0x68:(2,0),
 **{m:(0,0) for m in (0x60,0x62,0x64,0x66,0x6A,0x6C,0x6E,0x70,0x72,0x74)}}
NULLE={0x3C,0x3E}
# opcode -> (octets avant la chaine, octets apres la chaine)
STR_OPS = {0x45:(2,0), 0x70:(0,2), 0x72:(0,2), 0x73:(0,0), 0x76:(0,0)}

class Desync(Exception): pass

def operande(d,p,prof=0):
    if prof>24 or p>=len(d): raise Desync("prof/fin")
    m=d[p]; p+=1
    if m&1 or m>0x74 or m in NULLE or m not in MODE: raise Desync(f"mode {m:#04x}")
    rec,n=MODE[m]
    if n=="str":
        f=d.find(b"\0",p)
        if f<0: raise Desync("chaine")
        p=f+1
    elif n:
        if p+n>len(d): raise Desync("tronque")
        p+=n
    for _ in range(rec): p=operande(d,p,prof+1)
    return p

def instr(d,p,modele_corrige):
    op=d[p]; p+=1
    r=RES[str(op)]
    if r["handler"]==INVAL: return p,"nop"
    if modele_corrige and op in STR_OPS:
        av,ap=STR_OPS[op]
        if op==0x70 and p<len(d) and d[p]==0xFF: return p+1,"op_70 <ff>"
        p+=av
        f=d.find(b"\0",p)
        if f<0: raise Desync("chaine opcode")
        nom=d[p:f].decode("latin-1",errors="replace"); p=f+1+ap
        return p,f'op_{op:02X} "{nom}"'
    if len(r["operandes"])!=1 or len(r["octets_directs"])!=1:
        raise Desync(f"conditionnel {op:#04x}")
    p+=r["octets_directs"][0]
    for _ in range(r["operandes"][0]): p=operande(d,p)
    return p,f"op_{op:02X}"

def suite(d,p,modele_corrige,maxi=100000):
    n=0; lignes=[]
    while p<len(d) and n<maxi:
        try: np_,t=instr(d,p,modele_corrige)
        except (Desync,IndexError,RecursionError): break
        if np_<=p: break
        lignes.append((p,t)); p=np_; n+=1
    return n,p,lignes

d=open("/home/jpeloille/RiderProjects/Ishar/Ishar/master/re/out/io/MAIN.IO","rb").read()
for corrige in (False,True):
    lab="MODELE CORRIGE (5 opcodes a chaine)" if corrige else "MODELE DU DOSSIER"
    print(f"===== {lab} =====")
    # mesure §14 a : points d'entree 0x500..0x64C
    best=(0,0,0)
    for e in range(0x500,0x64D):
        n,fin,_=suite(d,e,corrige,maxi=5000)
        if fin>best[2]: best=(e,n,fin)
    print(f"  entrees 0x500..0x64C : meilleure = {best[0]:#06x}, {best[1]} instr, s'arrete a {best[2]:#06x}"
          f"   (§14 : « aucune ne depasse 0x660 »)")
    # mesure §14 b : plus long decodage dans la zone de code
    top=(0,0)
    for e in range(0,0x5400):
        n,fin,_=suite(d,e,corrige,maxi=20000)
        if n>top[1]: top=(e,n)
    print(f"  zone de code (<0x5400) : record = {top[1]} instructions depuis {top[0]:#06x}"
          f"   (§14 : plafond 44)")
    print()
