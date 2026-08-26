exec(open("/tmp/bc/test46.py").read().split("d=open(")[0])
d=open("/home/jpeloille/RiderProjects/Ishar/Ishar/master/re/out/io/MAIN.IO","rb").read()
best=(0,0); tot=0; ok=0
for e in range(0,0x5400,2):
    n,fin,_=suite(d,e,True,maxi=20000); tot+=n
    if n>=100: ok+=1
    if n>best[0]: best=(n,e)
print(f"  zone de code (<0x5400), modele refusant les ambigus, table CORRIGEE :")
print(f"    record  : {best[0]} instructions depuis {best[1]:#06x}")
print(f"    total   : {tot} instructions")
print(f"    entrees decodant >= 100 instructions : {ok}")
print()
n,fin,lignes=suite(d,best[1],True,maxi=40)
print(f"  desassemblage depuis {best[1]:#06x} :")
for a,t in lignes[:22]: print(f"    {a:#06x}  {t}")
