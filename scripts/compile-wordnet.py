"""Generate data-only local resources. Source: WordNet 3.0, Princeton University.
https://raw.githubusercontent.com/nltk/nltk_data/gh-pages/packages/corpora/wordnet.zip
Pass the downloaded zip path as the sole argument. No network or executable input.
"""
import collections, gzip, hashlib, io, re, struct, sys, zipfile
from pathlib import Path

root = Path(__file__).resolve().parents[1] / 'core'
source = Path(sys.argv[1])
if hashlib.sha256(source.read_bytes()).hexdigest() != 'cbda5ea6eef7f36a97a43d4a75f85e07fccbb4f23657d27b4ccbc93e2646ab59':
    raise ValueError('Unexpected WordNet data')
z = zipfile.ZipFile(source)
license_text = z.read('wordnet/LICENSE').decode().strip()
(root/'WORDNET-LICENSE.txt').write_text('\n'.join(l.rstrip() for l in license_text.splitlines())+'\n',encoding='utf8',newline='\n')
kinds = {'05':'nature animals','06':'technology objects','13':'food','17':'geography','20':'nature plants',
         '27':'science materials','09':'science concepts','19':'science physics','22':'science processes',
         '25':'science shapes','23':'math measurement','28':'time','15':'geography places','04':'sport activities'}
exclude = re.compile(r"\b(?:offensive|vulgar|derogatory|obsolete|archaic|obscene|disparaging|formerly|usually offensive|slur|sexual|sex|pornographic|genitals|genus|species of|penis|racist|prostitute|narcotic|killer|bomb|suicide|weapon|racial|slang|brand name|copyright|trademark|drug|abusive|pejorative|dated|current|largest|smallest|most common|first known)\b",re.I)
def lines(name):
    for line in io.TextIOWrapper(z.open('wordnet/'+name),encoding='ascii'):
        if not line.startswith(' '):
            yield line.strip()

def bucket(key):
    b=0
    for c in key:
        b=(b*31+ord(c))%1024
    return b

rows=[[] for _ in range(1024)]
pools=collections.defaultdict(list)
maps=set()
words=set()
with_syn=set()
exceptions=set()
related=set()
opposites=set()
for wordtype in ['noun','verb','adj','adv']:
    # Keep exceptional word forms out of the dictionary's headword count.
    for record in lines(wordtype+'.exc'):
        forms=record.split()
        if len(forms)<2:continue
        key=forms[0].replace('_',' ')
        if not re.fullmatch(r"[a-z][a-z0-9 '.-]{0,56}",key):continue
        for base in forms[1:]:
            root_word=base.replace('_',' ')
            if (key,wordtype,root_word) in exceptions or root_word==key:continue
            exceptions.add((key,wordtype,root_word))
            rows[bucket('!'+key)].append('\t'.join(('!'+key,wordtype,root_word,'')))
    syn={}
    antonyms=collections.defaultdict(list)
    for line in lines('data.'+wordtype):
        header,gloss=line.split(' | ',1)
        f=header.split()
        end=4+int(f[3],16)*2
        names=[re.sub(r'\((?:a|p|ip)\)$','',n.replace('_',' ')) for n in f[4:end:2]]
        # Lexical links use one-based, two-hex-digit source and target
        # word indices. Never apply an opposite to all synonyms in a group.
        for i in range(end+1,end+1+4*int(f[end]),4):
            if f[i]!='!':continue
            a,b=int(f[i+3][:2],16),int(f[i+3][2:],16)
            if a and b and f[i+2]==('r' if wordtype=='adv' else wordtype[0]):
                antonyms[f[0]].append((names[a-1].lower(),f[i+1],b-1))
        links=[(f[i],f[i+1]) for i in range(end+1,end+1+4*int(f[end]),4) if f[i] in ('@','%p','#p','~','%s') or (wordtype=='adj' and f[i]=='&')]
        syn[f[0]]=f[1],names,gloss.split('; "')[0].strip().replace('\t',' '),links
    for line in lines('index.'+wordtype):
        fields=line.split()
        key=fields[0].replace('_',' ')
        if not re.fullmatch(r"[a-z][a-z0-9 '.-]{0,56}",key):continue
        ids=fields[-int(fields[2]):]
        words.add(key)
        for rank,index in enumerate(ids):
            kind,names,gloss,links=syn[index]
            other=[name for name in names if name.lower()!=key]
            if other:with_syn.add(key)
            row=[key,wordtype,gloss,', '.join(other)]
            opposite=[]
            for name,ref,target in antonyms.get(index,()):
                if name==key and ref in syn:
                    antonym=syn[ref][1][target]
                    if antonym.lower()!=key and antonym not in opposite:opposite.append(antonym)
            if opposite:
                opposites.add(key)
                rows[bucket('-'+key)].append('\t'.join(('-'+key,wordtype,gloss,', '.join(opposite))))
            # WordNet's adjective "similar to" pointer is not strict synonymy.
            # Index it separately so the answer can make that distinction.
            if wordtype=='adj' and not other:
                near=[]
                for rel,ref in links:
                    if rel!='&' or ref not in syn:continue
                    for name in syn[ref][1]:
                        if name.lower()!=key and name not in near:near.append(name)
                if near:
                    related.add(key)
                    rows[bucket('~'+key)].append('\t'.join(('~'+key,wordtype,gloss,', '.join(near[:6]))))
            if not rank and wordtype=='noun' and kind in kinds and not exclude.search(key+' '+gloss):
                if kind in ('05','06','13','20','27') and len(key)<=42 and len(gloss)<=230:
                    used={key}
                    for rel,ref in sorted(links,key=lambda t:('%p','%s','#p','@','~').index(t[0])):
                        if ref not in syn:continue
                        _,labels,note,_=syn[ref]
                        name=labels[0]
                        if name.lower() in used or exclude.search(name+' '+note) or len(note)>230 or len(name)>44:continue
                        row.extend([{'@':'Type of','~':'Example','%p':'Has part','#p':'Part of','%s':'Material'}[rel],name,note])
                        used.add(name.lower())
                        if len(used)==7:break
                    if len(row)==7:
                        # Give leaf concepts a second meaningful relationship.
                        for rel,ref in links:
                            if rel!='@' or ref not in syn:continue
                            for direction,sibling in syn[ref][3]:
                                if direction!='~' or sibling==index or sibling not in syn:continue
                                _,labels,note,_=syn[sibling]
                                if len(note)<=220 and len(labels[0])<=44 and not exclude.search(labels[0]+' '+note):
                                    row.extend(['Related type',labels[0],note]); break
                            break
                    if len(row)>=10:maps.add(key)
                if len(ids)==1 and names[0]==key and 4<=len(key)<=27 and re.fullmatch('[a-z -]+',key) and 25<=len(gloss)<=105 and not re.search(r'[";()<>]|'+r'\b'+re.escape(key)+r'\b',gloss,re.I):
                    pools[kinds[kind]].append((hashlib.sha256(key.encode()).hexdigest(),gloss,key))
            rows[bucket(key)].append('\t'.join(row))
# Common UK usage comes first, including phrases missing from WordNet.
# Keep the alternatives explicitly tied to a particular sense.
everyday=set()
for line in (root/'everyday-synonyms.tsv').read_text(encoding='utf8').splitlines():
    terms,context=line.split('\t')
    labels=terms.split('|')
    assert len(set(labels))==len(labels)>=2 and context
    for word in labels:
        assert word and word.isascii() and word==word.lower().strip()
        everyday.add(word)
        alternatives=[other for other in labels if other!=word]
        rows[bucket('='+word)].append('\t'.join(('='+word,'everyday',context,', '.join(alternatives))))
print(len(everyday),'terms with contextual suggestions')
# Stratify rather than allowing animal names to dominate the quizzes.
cards=[]
seen=set()
for pool in pools.values():pool.sort(reverse=True)
while len(cards)<6000 and any(pools.values()):
    for topic in sorted(pools):
        if not pools[topic] or len(cards)>=6000:continue
        _,gloss,key=pools[topic].pop()
        if gloss.lower() in seen:continue
        seen.add(gloss.lower())
        cards.append(topic+'\tWhich term means “'+gloss+'”?\t'+key)
assert len(cards)>=5000 and len(maps)>=5000
(root/'lexical-quiz.tsv').write_text('\n'.join(cards)+'\n',encoding='utf8',newline='\n')
chunks=[gzip.compress(('\n'.join(bucket)+'\n').encode(),compresslevel=6,mtime=0) for bucket in rows]
notice=license_text.encode()
with (root/'wordnet.pack').open('wb') as out:
    out.write(struct.pack('<I',len(notice))+notice)
    offset=out.tell()+1025*4
    for chunk in chunks:
        out.write(struct.pack('<I',offset));offset+=len(chunk)
    out.write(struct.pack('<I',offset))
    for chunk in chunks:out.write(chunk)
print(len(opposites),'terms with sense-specific opposites')
print(len(exceptions),'inflection links,',len(related-with_syn),'additional terms with similar adjectives')
print(len(cards),'quiz cards,',len(words),'terms,',len(with_syn),'with synonyms,',len(maps),'concept map keys,',offset,'bytes')
