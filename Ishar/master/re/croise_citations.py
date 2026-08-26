import re, bisect, collections, subprocess, os

L = "master/re/out/START.asm"
lines=[]
for ln in open(L, encoding='utf-8', errors='replace'):
    m = re.match(r'^([0-9A-F]{5}) (.)', ln)
    if m:
        lines.append((int(m.group(1),16), m.group(2)))
lines.sort(key=lambda t:t[0])
addrs=[a for a,_ in lines]; grades=[g for _,g in lines]

def grade(a):
    i = bisect.bisect_right(addrs, a)-1
    if i < 0: return 'hors'
    return grades[i]

# citations par fichier
cites = collections.defaultdict(set)   # addr -> set(files)
for root in ('Vm','Io','.'):
    for f in os.listdir(root):
        if not f.endswith('.cs'): continue
        p = os.path.join(root,f) if root!='.' else f
        if '/obj/' in p: continue
        txt=open(p,encoding='utf-8',errors='replace').read()
        for m in re.finditer(r'IMG:([0-9A-Fa-f]{4,5})', txt):
            cites[int(m.group(1),16)].add(p)

buckets=collections.defaultdict(list)
for a in sorted(cites):
    buckets[grade(a)].append(a)

names={' ':'flot (descente depuis point d entree)','+':'flot 2e passe (graine trous.py)','?':'lecture LINEAIRE non verifiee','.':'vidage hexa (donnees/refus)','hors':'hors listing'}
print("=== citations IMG: du C#, classees par degre de certitude du listing ===")
tot=sum(len(v) for v in buckets.values())
for k in [' ','+','?','.','hors']:
    v=buckets.get(k,[])
    print(f"  {names[k]:48s} {len(v):4d}  ({100*len(v)/tot:.1f} %)")
print(f"  total {tot}")
for k in ['?','.','hors']:
    v=buckets.get(k,[])
    if not v: continue
    print(f"\n--- {names[k]} : {len(v)} adresses ---")
    for a in v:
        print(f"  IMG:{a:05X}  <- {', '.join(sorted(cites[a]))}")
