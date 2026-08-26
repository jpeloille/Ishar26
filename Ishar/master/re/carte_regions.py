import json, re, os
d=json.load(open('master/re/out/map.json')); fonc=d['fonctions']
cites=set()
for root in ('Vm','Io','.'):
    for fn in os.listdir(root):
        if fn.endswith('.cs'):
            p=os.path.join(root,fn) if root!='.' else fn
            for m in re.finditer(r'IMG:([0-9A-Fa-f]{4,5})',open(p,encoding='utf-8',errors='replace').read()):
                cites.add(int(m.group(1),16))
reg=[(0x00000,0x02600,"amorce, DOS, VGA, interruptions"),
     (0x02600,0x02900,"ordonnanceur + boucle d'interpretation"),
     (0x02900,0x06900,"gestionnaires d'opcodes"),
     (0x06900,0x07200,"decodeur d'operandes + chaines"),
     (0x07200,0x08C00,"disposition memoire, objets, ressources"),
     (0x08C00,0x0F000,"son, fichiers, divers"),
     (0x0F000,0x15A66,"rendu / terrain / bas niveau")]
print(f"{'region':38s} {'octets flot':>11s} {'cites':>7s} {'%':>6s}")
for lo,hi,nom in reg:
    tot=cit=0
    for a,v in fonc.items():
        if lo<=v['lo']<hi:
            tot+=v['octets']
            if any(v['lo']<=c<=v['hi'] for c in cites): cit+=v['octets']
    print(f"IMG:{lo:05X}-{hi:05X} {nom:19.19s} {tot:11d} {cit:7d} {100*cit/tot if tot else 0:5.0f}%")
