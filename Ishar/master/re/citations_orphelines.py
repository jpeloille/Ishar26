import json, re, os, bisect, collections
d = json.load(open('master/re/out/map.json'))
fonc = d['fonctions']

cites=set()
for root in ('Vm','Io','.'):
    for fn in os.listdir(root):
        if not fn.endswith('.cs'): continue
        p = os.path.join(root,fn) if root!='.' else fn
        txt=open(p,encoding='utf-8',errors='replace').read()
        for m in re.finditer(r'IMG:([0-9A-Fa-f]{4,5})', txt):
            cites.add(int(m.group(1),16))

# une fonction est "citee" si une citation tombe dans [lo,hi]
rows=[]
for a,v in fonc.items():
    lo,hi,oc = v['lo'], v['hi'], v['octets']
    dedans = any(lo <= c <= hi for c in cites)
    rows.append((oc, int(a,16), lo, hi, dedans, v['instr']))
rows.sort(reverse=True)

vus  = [r for r in rows if r[4]]
noirs= [r for r in rows if not r[4]]
print(f"fonctions du flot : {len(rows)}   citees par le C# : {len(vus)}   jamais citees : {len(noirs)}")
print(f"octets            : {sum(r[0] for r in rows)}   citees : {sum(r[0] for r in vus)}   jamais : {sum(r[0] for r in noirs)}")
print()
print("=== les 25 plus grosses routines du flot que AUCUN commentaire C# ne cite ===")
for oc,a,lo,hi,_,ins in noirs[:25]:
    print(f"  IMG:{a:05X}  {oc:5d} o  {ins:4d} instr.")
