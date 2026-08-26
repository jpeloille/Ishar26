import struct, importlib.util, sys
spec=importlib.util.spec_from_file_location("t","/tmp/bc/test45.py")
# on reutilise les fonctions sans relancer les mesures : on recopie le minimum
exec(open("/tmp/bc/test45.py").read().split("d=open(")[0])
d=open("/home/jpeloille/RiderProjects/Ishar/Ishar/master/re/out/io/MAIN.IO","rb").read()

# table de 76 paires (u16, 0x0000) reperee a 0x5326
tbl=[]; off=0x5326
while off+4<=len(d):
    v,z=struct.unpack_from("<HH",d,off)
    if z!=0: break
    tbl.append(v); off+=4
print(f"table @0x5326 : {len(tbl)} entrees, {min(tbl):#06x}..{max(tbl):#06x}\n")

for corrige in (False,True):
    res=[]
    for v in tbl:
        n,fin,_=suite(d,v,corrige,maxi=20000)
        res.append((v,n,fin))
    ok=[r for r in res if r[1]>=44]
    tot=sum(r[1] for r in res)
    print(f"{'CORRIGE' if corrige else 'DOSSIER':<8} : {tot:>5} instructions au total, "
          f"{len(ok):>2}/{len(tbl)} entrees depassent 44 instr, record = {max(r[1] for r in res)}")
print()
# detail du meilleur, modele corrige
res=[(v,)+suite(d,v,True,maxi=20000)[:2] for v in tbl]
res.sort(key=lambda r:-r[1])
print("  5 meilleures entrees (modele corrige) :")
for v,n,fin in res[:5]:
    print(f"    {v:#06x} -> {n:>5} instr, s'arrete a {fin:#06x}")
print()
v,n,fin=res[0]
_,_,lignes=suite(d,v,True,maxi=40)
print(f"  debut du desassemblage depuis {v:#06x} :")
for a,t in lignes[:24]: print(f"    {a:#06x}  {t}")
