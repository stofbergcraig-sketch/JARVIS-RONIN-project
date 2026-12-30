"""Build the data-only offline index using pinned snapshots. See docs/OFFLINE-SOURCES.md.
Run using Python 3.11+ and pass the input directory. No downloads, extraction or code execution.
"""
import csv
import hashlib
import io
import json
import re
import sys
import tarfile
import unicodedata
from collections import Counter, defaultdict
from pathlib import Path

data = Path(sys.argv[1])
out = Path(__file__).resolve().parents[1] / 'core' / 'reference.tsv'
pins = {
    'elements.csv': '8180771620bba1dcef912a54b081f244aaa33d37949242ebd6442d34362ba1e9',
    'nobel.json': 'f497495ad4c4eb49ee6bbd5802c7f9f125251431c1257bf438d99e46c761e14e',
    'f1-csv.pkg': '4e676fbff7e7055b3ad5fd15d8d44696dbd637b13fa95d6dbce2aa18817decf0',
    'pg.csv': '585d9527f0e569be358c8941a811431c62794e22773bbb8088c1c464073c2841',
    'paintings.csv': '620eed3deeba79473e9117d0e686795a4b6e2d7559c6d3cb21770ed6a839e0b7',
    'planets.csv': '08befcdac14fd4a7adf2a76d43f5c94e07b2bbaca6f2e9ae4a2275e9ccf52151',
    'airports.csv': '23576b3d9fd9b5de36615d2e9f59ffeeeadf98846a4f3a6327134a654c9c391f'
}
for name, expected in pins.items():
    with (data/name).open('rb') as src:
        if hashlib.file_digest(src, 'sha256').hexdigest() != expected:
            raise ValueError('Unexpected reference snapshot: ' + name)

rows = []
counts = Counter()
def add(topic, *fields):
    entry = [topic] + [' '.join(x.split()).strip() for x in fields]
    if len(entry) != 6 or any(len(s) > 175 or any(ord(c) < 32 for c in s) for s in entry):
        raise ValueError(entry)
    rows.append('\t'.join(entry))
    counts[topic] += 1

def records(name):
    with (data/(name+'.csv')).open(encoding='utf-8-sig', newline='') as src:
        yield from csv.DictReader(src)

def normal(text):
    return ''.join(c for c in unicodedata.normalize('NFD', text.casefold()) if c.isalnum())

# Stable non-safety properties only. Do not infer a melting point or weight for an isotope.
for e in records('elements'):
    name = {'Aluminum':'Aluminium', 'Cesium':'Caesium'}.get(e['Name'], e['Name'])
    add('element',name,e['Symbol'],e['AtomicNumber'],e['GroupBlock'],e['StandardState'])

# Avoid provisional results or a partial season. Keep joint winners on a single line.
end_year = '2025'
prizes = json.loads((data/'nobel.json').read_bytes())['prizes']
for prize in prizes:
    if prize['year'] > end_year or not prize.get('laureates'):
        continue
    winners = [' '.join(person.get(k,'') for k in ['firstname','surname']).strip()
               for person in prize['laureates']]
    if not all(winners) or len(winners)>3:
        raise ValueError(prize['category']+prize['year'])
    add('prize',prize['category'],prize['year'],*(winners+['',''])[:3])

with tarfile.open(data/'f1-csv.pkg','r:gz') as archive:
    def f1(name):
        member=archive.getmember('package/data/f1db-'+name+'.csv')
        assert member.isfile() and member.size < 20000000
        with io.TextIOWrapper(archive.extractfile(member), encoding='utf-8-sig', newline='') as src:
            yield from csv.DictReader(src)
    drivers = {r['id']:r['name'] for r in f1('drivers')}
    teams = {r['id']:r['name'] for r in f1('constructors')}
    circuits = {r['id']:r['fullName'] for r in f1('circuits')}
    gp = {r['id']:r['fullName'] for r in f1('grands-prix')}
    races = {r['id']:r for r in f1('races')}
    champions = {r['year']:teams[r['constructorId']] for r in f1('seasons-constructor-standings')
                 if r['positionNumber']=='1' and r['championshipWon']=='true'}
    for r in f1('seasons-driver-standings'):
        if r['year'] <= end_year and r['positionNumber']=='1' and r['championshipWon']=='true':
            add('champion',r['year'],drivers[r['driverId']],champions.get(r['year'],''),'','')
    for r in f1('races-race-results'):
        if r['year'] > end_year or r['positionNumber']!='1' or r['sharedCar']=='true':
            continue
        race=races[r['raceId']]
        if race['grandPrixId']=='indianapolis':
            continue
        add('race',gp[race['grandPrixId']],r['year'],drivers[r['driverId']],teams[r['constructorId']],circuits[race['circuitId']])

# One unambiguous code per scheduled, open airport. No coordinates or live flight claims.
airports=[r for r in records('airports') if r['scheduled_service']=='yes' and r['type'] in
          ('large_airport','medium_airport') and re.fullmatch('[A-Z]{3}',r['iata_code'])]
codes=Counter(r['iata_code'] for r in airports)
for r in airports:
    if codes[r['iata_code']]==1 and r['municipality'] and len(r['name'])<=80:
        add('airport',r['iata_code'],r['name'],r['municipality'],r['icao_code'],r['type'].split('_')[0])

# Bibliographic facts only. Exclude ambiguous titles, co-authors, translations
# without an identified author and non-specific titles such as "Collected Works".
skip=re.compile(r'\b(?:vol(?:ume)?s?|book [ivx\d]+|poems|collected|complete|selected|works|untitled|anonymous|various|unknown|selections?|translator|translation|letters|essays|anthology|contents|novels|tales of|juvenile|no |part [ivx\d]+|issue|edition|manual|new series|stories|et al|illustrations|photographs|magazine|memoirs|fragments?|scenes?|notes?|index|editor|portraits?|negro|racial|nude|naked|erotic|sex|suicide|slavery)\b',re.I)
def suitable(title,classic=False):
    return (4 if classic else 9)<=len(title)<=67 and (1 if classic else 2)<=len(title.split())<=11 and not skip.search(title) and not re.search(r'[;:\[\]<>/_()\n"{}?!=#|$]|\d{2}',title)

def unique(pool,kind,limit):
    seen=set()
    authors=defaultdict(set)
    for _,title,who,_ in pool:
        authors[normal(title)].add(normal(who))
    for key,title,who,extra in sorted(pool, key=lambda x:(not (kind=='book' and x[2] in priority),x[0])):
        canon=normal(title)
        if len(authors[canon])!=1 or canon in seen or counts[kind]>=limit:
            continue
        seen.add(canon)
        add(kind,title,who,str(key),extra,'')

priority = set("""Jane Austen|Lewis Carroll|Charlotte Brontë|Anne Brontë|Emily Brontë|Charles Dickens|Mary Wollstonecraft Shelley|Bram Stoker|F. Scott Fitzgerald|Herman Melville|Mark Twain|William Shakespeare|Robert Louis Stevenson|Arthur Conan Doyle|Jules Verne|H. G. Wells|Edgar Allan Poe|Virginia Woolf|Louisa May Alcott|Oscar Wilde|Daniel Defoe|Nathaniel Hawthorne|Frances Hodgson Burnett|Leo Tolstoy|Fyodor Dostoyevsky|Jack London|George Eliot|Joseph Conrad|Edith Wharton|Victor Hugo|Alexandre Dumas|D. H. Lawrence|L. Frank Baum|Rudyard Kipling|Agatha Christie|Franz Kafka|Harriet Beecher Stowe|Kenneth Grahame|Jonathan Swift|James Joyce|Thomas Hardy|J. M. Barrie|R. L. Stevenson|Beatrix Potter|L. M. Montgomery""".split('|'))
books=[]
for r in records('pg'):
    if r['Type']!='Text' or r['Language']!='en' or not r['LoCC'].startswith('P') or not r['Text#'].isdigit():
        continue
    title=r['Title'].splitlines()[0].strip(' .') if r['Title'] else ''
    title=re.split(r'; or,|: ',title,maxsplit=1,flags=re.I)[0].strip()
    author=r['Authors'].split('; ')
    if any('[' not in credit or not credit.endswith(']') for credit in author[1:]):
        continue
    match=re.fullmatch(r"([^,\[\]]{2,24}), ([^,\[\]]{1,40}), \d{4}-\d{4}",author[0])
    if not match:
        continue
    author=re.sub(r" \([^)]+\)$","",match[2])+" "+match[1]
    if re.search(r'[();:_\d]|Rev\.|Sir |Baron |Earl |Lord |Duke |Madame ',author) or len(author)>38:
        continue
    if suitable(title,author in priority):
        books.append((int(r['Text#']),title,author,''))
unique(books,'book',3300)
csv.field_size_limit(1000000)
art=[]
for r in records('paintings'):
    if r['classification']!='Painting' or r['accessioned']!='1' or not suitable(r['title']):
        continue
    a=r['attribution']
    if not (2<=len(a.split())<=6 and len(a)<50) or re.search(r'\b(?:circle|studio|workshop|follower|after|and|unknown|school|style|attributed|master|possibly|probably|painter|artist|anonymous|associate|copy|manner|imitator|formerly|french|american|italian|german|dutch|english|florentine|spanish)\b|[,;:?\d&\[\]\(\)]',a,re.I):
        continue
    art.append((int(r['objectid']),r['title'],a,r['displaydate'] if re.fullmatch('[12][0-9]{3}',r['displaydate']) else ''))
unique(art,'art',1250)

# Discovery year is the archive field, not a prediction or the date RONIN read it.
for r in records('planets'):
    if r['disc_year'] and r['disc_year']<=end_year and r['hostname'] and r['discoverymethod']:
        add('planet',r['pl_name'],r['hostname'],r['disc_year'],r['discoverymethod'],'')
assert counts['element']==118 and counts['champion']==76 and sum(counts.values())-counts['planet']>5000
assert len(rows)==len(set(rows))
out.write_text('\n'.join(sorted(rows))+'\n',encoding='utf8',newline='\n')
print(len(rows),'records',dict(counts))
