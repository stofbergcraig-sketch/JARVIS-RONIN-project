"""Convert pinned CC0 meshes to a bounded, geometry-only offline library.
Usage: python -I scripts/compile-surfaces.py <bare data repo> [approved JSON list]
The default input is the shipped inventory. No networking, imported code, textures,
scripts, materials, paths, external GLTF buffers or animation tracks are loaded.
"""
import collections, gzip, hashlib, json, math, re, struct, subprocess, sys
from pathlib import Path

root=Path(__file__).resolve().parents[1]/'core'
manifest=root/'surface-library.tsv'
target=root/'surfaces.pack'
repo=Path(sys.argv[1]).resolve(strict=True)
safe_name=re.compile('[A-Za-z0-9_. -]{1,90}')
counts=collections.Counter()
identity=(1,0,0,0,0,1,0,0,0,0,1,0)

def require(flag,why):
    if not flag:raise ValueError(why)

def transform(node):
    if 'matrix' in node:
        m=node['matrix']
        require(len(m)==16 and m[3::4]==[0,0,0,1],'matrix')
        return tuple(m[4*j+i] for i in range(3) for j in range(4))
    x,y,z,w=node.get('rotation',(0,0,0,1))
    u,v,s=node.get('scale',(1,1,1))
    a,b,c=node.get('translation',(0,0,0))
    require(abs(x*x+y*y+z*z+w*w-1)<.002,'bad rotation')
    return ((1-2*y*y-2*z*z)*u,2*(x*y-w*z)*v,2*(x*z+w*y)*s,a,
            2*(x*y+w*z)*u,(1-2*x*x-2*z*z)*v,2*(y*z-w*x)*s,b,
            2*(x*z-w*y)*u,2*(y*z+w*x)*v,(1-2*x*x-2*y*y)*s,c)

def multiply(left,right):
    return tuple((left[i+3] if j==3 else 0)+sum(left[i+k]*right[k*4+j] for k in range(3))
                 for i in (0,4,8) for j in range(4))

def readable(name):
    name=re.sub(r'([a-z])([A-Z])',r'\1 \2',name.replace('(Clone)',''))
    name=re.sub(r'[_\-]+',' ',name)
    name=re.sub(r'\b(?:cube|mesh|object|cylinder|sphere|plane|circle|primitive|collection|group|node|poly surface|material|scene)\.?\s*\d*\s*$','',name,flags=re.I)
    name=re.sub(r'[^a-zA-Z0-9 .+-]+',' ',name)
    name=re.sub(r'\s+',' ',name).strip(' .-')[:42]
    if not re.search('[A-Za-z]',name):return ''
    return name[0].upper()+name[1:]

def decode(raw):
    require(48<=len(raw)<=1100000 and struct.unpack_from('<4sII',raw)==(b'glTF',2,len(raw)),'header')
    size,tag=struct.unpack_from('<II',raw,12)
    require(size<min(len(raw)-28,350000) and tag==0x4e4f534a,'json')
    doc=json.loads(raw[20:20+size])
    size2,tag=struct.unpack_from('<II',raw,20+size)
    require(size2==len(raw)-28-size and tag==0x004e4942,'binary')
    require(len(doc['buffers'])==1 and 'uri' not in doc['buffers'][0] and not doc.get('skins'),'buffer')
    require(set(doc.get('extensionsRequired',[]))<={'KHR_materials_unlit','KHR_texture_transform'},'extension')
    chunk=memoryview(raw)[size+28:]
    def access(key,position):
        ac=doc['accessors'][key]
        require('sparse' not in ac and 'bufferView' in ac,'sparse')
        view=doc['bufferViews'][ac['bufferView']]
        require(view['buffer']==0 and not view.get('extensions'),'view')
        if position:
            require(ac['type']=='VEC3' and ac['componentType']==5126,'position')
            fmt=struct.Struct('<fff')
        else:
            require(ac['type']=='SCALAR' and ac['componentType'] in (5121,5123,5125),'index')
            fmt=struct.Struct({5121:'<B',5123:'<H',5125:'<I'}[ac['componentType']])
        off=view.get('byteOffset',0)
        begin=off+ac.get('byteOffset',0)
        n=ac['count']; stride=view.get('byteStride',fmt.size)
        require(0<n<=65000 and fmt.size<=stride<=252 and 0<=off<=begin and
                begin+(n-1)*stride+fmt.size<=off+view['byteLength']<=len(chunk),'bounds')
        return [fmt.unpack_from(chunk,begin+i*stride) for i in range(n)]
    vertices=[];groups=[]
    seen=set()
    def visit(index,parent,depth):
        require(0<=index<len(doc['nodes']) and index not in seen and depth<40 and len(seen)<400,'graph')
        seen.add(index)
        node=doc['nodes'][index]
        m=multiply(parent,transform(node))
        if 'mesh' in node:
            a,b,c,d,e,f,g,h,i,j,k,l=m
            det=a*(f*k-j*g)-b*(e*k-i*g)+c*(e*j-i*f)
            require(abs(det)>1e-16,'singular')
            mesh=doc['meshes'][node['mesh']]
            label=readable(node.get('name',mesh.get('name','')))
            for p in mesh['primitives']:
                require(p.get('mode',4)==4 and not p.get('extensions'),'mode')
                xyz=access(p['attributes']['POSITION'],True)
                require(len(vertices)+len(xyz)<65000,'large')
                if 'indices' in p:indices=[t[0] for t in access(p['indices'],False)]
                else:indices=list(range(len(xyz)))
                require(len(indices)%3==0 and 0<=min(indices)<=max(indices)<len(xyz),'indices')
                start=len(vertices)
                vertices.extend((a*x+b*y+c*z+d,e*x+f*y+g*z+h,i*x+j*y+k*z+l) for x,y,z in xyz)
                groups.append((label,det<0,start,indices))
        for child in node.get('children',[]):visit(child,m,depth+1)
    for index in doc['scenes'][doc.get('scene',0)]['nodes']:visit(index,identity,0)
    require(3<=len(vertices) and sum(len(g[3]) for g in groups)<=59997,'large')
    low=[];high=[]
    for col in zip(*vertices):
        low.append(min(col));high.append(max(col))
    span=max(hi-lo for hi,lo in zip(high,low))
    require(1e-6<=span<100000 and all(math.isfinite(v) for p in vertices for v in p),'size')
    cx,cy,cz=((hi+lo)*.5 for hi,lo in zip(high,low))
    scale=63000/span
    points=[(round((x-cx)*scale),round((y-cy)*scale),round((z-cz)*scale)) for x,y,z in vertices]
    # Merge split normals at UV seams by position within each primitive.
    # No artificial triangle slices. Islands are connected by complete edges.
    sections=[]
    for label,flip,start,indices in groups:
        parent={};edges={};tri=[]
        def leader(n):
            while parent[n]!=n:
                parent[n]=parent[parent[n]]
                n=parent[n]
            return n
        for ix in range(0,len(indices),3):
            a,b,c=pts=(points[start+indices[ix]],points[start+indices[ix+1]],points[start+indices[ix+2]])
            ux,uy,uz=b[0]-a[0],b[1]-a[1],b[2]-a[2]
            vx,vy,vz=c[0]-a[0],c[1]-a[1],c[2]-a[2]
            if uy*vz==uz*vy and ux*vz==uz*vx and ux*vy==uy*vx:continue
            t=len(tri)
            parent[t]=t
            tri.append((a,c,b) if flip else pts)
            for p,q in ((a,b),(b,c),(c,a)):
                key=(p,q) if p<q else (q,p)
                if key in edges:parent[leader(t)]=leader(edges[key])
                else:edges[key]=t
        chunks=collections.defaultdict(list)
        for t,f in enumerate(tri):chunks[leader(t)].append(f)
        # Retain pieces from one named node as one assembly when possible.
        if len(groups)>1 or not 1<len(chunks)<=24:
            if tri:sections.append((label,tri))
        else:
            sections.extend(('',tris) for tris in chunks.values())
    require(len(sections)>0,'empty')
    if len(sections)>24:
        sections.sort(key=lambda t:len(t[1]),reverse=True)
        sections=sections[:23]+[('Detail group',[triangle for section in sections[23:] for triangle in section[1]])]
    mesh={};surfaces=[];fingerprint=hashlib.sha256()
    labels=set()
    for index,(label,triangles) in enumerate(sections,1):
        if not label or label in labels:label='Section '+str(index)
        if label in labels:label='Surface '+str(index)
        labels.add(label)
        # Two-sided cards sometimes store one triangle twice with reversed
        # winding. The preview is double sided and native mesh exports need a
        # single facet per face within a group, including merged detail groups.
        distinct={}
        for triangle in triangles:distinct.setdefault(tuple(sorted(triangle)),triangle)
        indices=[mesh.setdefault(p,len(mesh)) for tri in distinct.values() for p in tri]
        surfaces.append((label,indices))
    require(len(mesh)>=4 and len(mesh)<65000,'small')
    require(sum(len(indices) for label,indices in surfaces)>0,'empty surface')
    # Identical vertex clouds count once even if the
    # input colour, texcoords, ordering, name, overall size or file ID differs.
    fingerprint.update(b''.join(struct.pack('<hhh',*p) for p in sorted(mesh)))
    for ix in range(3):
        if max(high[ix]-low[ix],0)<.0005*span:raise ValueError('flat')
    data=bytearray(struct.pack('<fHB',max(25,min(span*1000,10000)),len(mesh),len(surfaces)))
    for vertex in mesh:data.extend(struct.pack('<hhh',*vertex))
    for label,indices in surfaces:
        data.extend(struct.pack('<B',len(label)))
        data.extend(label.encode('ascii'))
        data.extend(struct.pack('<H',len(indices)))
        data.extend(struct.pack('<'+'H'*len(indices),*indices))
    return bytes(data),fingerprint.digest(),len(surfaces),sum(len(s[1]) for s in surfaces)//3

makers={'the':'The Base Mesh','kenney':'Kenney','quaternius':'Quaternius','kaykit':'KayKit'}
popular={'acoustic_guitar':'acoustic guitar','advocado':'avocado','advocado_half':'avocado half',
         'cabinet_tv':'TV cabinet','bathroom_sink':'bathroom sink','air_hockey':'air hockey table',
         'car_hatchback':'hatchback','car_police':'police car','sedan_sports':'sports saloon',
         'truck_flat':'flatbed truck','suv_luxury':'luxury SUV','ambulance':'ambulance',
         'truck_green':'green truck','tractor_police':'police tractor','boat_speed_a':'speedboat',
         'boat_fan':'airboat','submarine_yellow':'yellow submarine'}
def subject(pack,item):
    if pack=='kenney-minigolf-kit' and item in ('open','gap','side','ramp','corner','end','wall','bridge','start'):
        return 'mini golf '+item+' section'
    if pack=='kenney-marble-kit' and item in ('bend','bump','wave','cross','curve','funnel'):
        return 'marble run '+item
    if pack=='quaternius-cars' and item=='cop':return 'police patrol car'
    if pack=='kenney-toy-car-kit' and item=='road':return 'toy road'
    if item in popular:return popular[item]
    item=re.sub('^(?:environment|prop|food_ingredient|food_item|item|decoration|animal|decor|scenery|detail|furniture)_','',item)
    item=re.sub(r'_(?:0?1|a)$','',item)
    item=re.sub(r'([a-z])([A-Z])',r'\1 \2',item)
    title=' '.join(re.sub('[_-]',' ',item).lower().split())
    title=re.sub(r'([a-wyz])(\d+)$',r'\1 \2',title)
    title=re.sub(r'\b(?:none|round|square|bevel) hq ',lambda m:m[0].replace('hq ',''),title)
    title=re.sub(r'^(?:hq|lq) ','',title)
    title=re.sub(r'([a-z]) ([a-z])$',lambda m:m[1]+' '+m[2].upper(),title)
    if re.fullmatch(r'[a-z]{1,2}|[a-z0-9 ]*(?:block|building|wall|base|door|window|roof|panel|floor|tile|arch|part|detail)(?: [A-Z0-9])?',title):
        context=re.sub(r'\b(?:kit|bits|ultimate|megakit|3d|models|modular)\b','',' '.join(pack.split('-')[1:])).strip()
        if context and context not in title:title=context+' '+title
    return ' '.join(title.split())

def approved():
    if len(sys.argv)==2:
        for line in manifest.read_text(encoding='utf8').splitlines():
            title,source,item,sha,h,parts,faces=line.split('\t')
            yield title,source,item,sha,h
    else:
        source=json.loads(Path(sys.argv[2]).read_bytes())
        priority={'the':0,'kenney':1,'kaykit':2,'quaternius':3}
        for r in sorted(source,key=lambda r:(priority[r['path'].split('/')[1].split('-')[0]],r['path'])):
            pack=r['path'].split('/')[1]
            item=r['path'].split('/')[-1][:-4]
            title=subject(pack,item)
            yield title[:1].upper()+title[1:],pack,item,r['sha'],None

main=[];payload=[];entries=[]
seen=set()
names=set()
proc=subprocess.Popen(['git','-C',str(repo),'cat-file','--batch'],stdin=subprocess.PIPE,stdout=subprocess.PIPE)
for title,pack,item,sha,expected in approved():
    require(re.fullmatch('[a-f0-9]{40}',sha) and safe_name.fullmatch(item) and safe_name.fullmatch(pack)
            and pack.split('-')[0] in makers,'manifest')
    proc.stdin.write((sha+'\n').encode('ascii'));proc.stdin.flush()
    header=proc.stdout.readline().split()
    require(len(header)==3 and header[0]==sha.encode('ascii') and header[1]==b'blob' and 0<int(header[2])<=1100000,'blob')
    raw=proc.stdout.read(int(header[2]))
    require(len(raw)==int(header[2]) and proc.stdout.read(1)==b'\n','truncation')
    digest=hashlib.sha256(raw).hexdigest()
    require(expected is None or expected==digest,'changed geometry')
    try:
        mesh,key,n,tri=decode(raw)
        require(key not in seen,'duplicate')
        require(tri>=12 and not re.search(r'(?i)\b(?:kitbash|astronaut|start point|placeholder|template|player|npc|rock pile test|debris|effect|particle|peg person|low detail|selection|emblem)\b',title),'unlabelled')
        require(not re.fullmatch(r'(?i)(?:name|nothing|new|model|assembly|example|design|reference|test|demo|product|prototype|section|metal|doorway|base|building|flag|shape|object|visual|file|item|my|me|you|window|private|screen|document|email|secret|credential|phone number|account|profile|mystery|scene|start|end|pistol|logo|something|thing|game|pause|resume|play|stop)',title),'general')
        require(re.fullmatch(r'[a-zA-Z0-9][a-zA-Z0-9 .-]{1,55}',title) and re.search(r'[a-zA-Z]{2}',title),'bad title')
        require(title.lower() not in names,'homonym')
    except ValueError as e:
        if expected is not None:raise
        counts[str(e)]+=1
        continue
    seen.add(key);names.add(title.lower())
    counts['meshes']+=1
    counts['separable']+=int(n>1)
    data=gzip.compress(mesh,compresslevel=6,mtime=0)
    entries.append('\t'.join([title,pack,item,sha,digest,str(n),str(tri)]))
    main.append('\t'.join([title,makers[pack.split('-')[0]],str(len(data)),str(n)]))
    payload.append(data)
    if len(entries)%1000==0:print(len(entries),flush=True)
proc.stdin.close()
require(proc.wait()==0,'data store')
metadata=('\n'.join(main)+'\n').encode('ascii')
rows='\n'.join(entries)+'\n'
if len(sys.argv)>2:
    manifest.write_text(rows,encoding='ascii',newline='\n')
else:
    require(manifest.read_text(encoding='ascii')==rows,'mismatched manifest')
with target.open('wb') as out:
    out.write(struct.pack('<4sI',b'RSF1',len(metadata)))
    out.write(metadata)
    for block in payload:out.write(block)
print(counts,round(target.stat().st_size/1e6,1),'MB')
