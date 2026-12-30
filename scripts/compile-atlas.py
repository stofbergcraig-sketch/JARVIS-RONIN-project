"""Compile the small offline RONIN index. No network, packages or personal data.
Source archive hashes are pinned to the import date. See docs/ATLAS.md before refreshing.
"""
from pathlib import Path
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED
import csv, io, json, hashlib, re, unicodedata, xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
DATA = ROOT / 'local/ronin-tools/atlas'
TARGET = ROOT / 'apps/scene/atlas'
PIN = {
    'ne_50m_admin_0_countries.geojson':'3E458FC036AD0A66411F2C1E6CAC49C5D7BFB81CB1123BC513B22511A2B7FDEB',
    'cities15000.zip':'86BA3B72F67CA54DEBFAE3C7A097DA5759C7C411DE2D7EF78D7E7372F0651032',
    'countryInfo.txt':'79F8F59EA01CBB40438BF1856DD6C2FF201F03F8FC72D0530B2646AAF603EF04',
    'windowsZones.xml':'9CF3DB6A31FB382FEE21B70BE6FEBA1E82766B0FCD06E6261FB7936A73E537FF',
    'LICENSE':'B4C0AE8EF04F7059F96CE5BBE0467F9FE6F6D81BBE13517701DFEB961FB4D0B6',
    'airports.csv':'D8A9CEE539E81664FD926483579C010B4D0F861DA198E9B13F66F2938A931F89',
    'admin1CodesASCII.txt':'F8F097F17C62CE2D751A235BE3CAE5CA5D099C5794D8EAB3AFB0385F08F05813',
}

def cleaned(s):
    return ' '.join(''.join(c for c in s if not unicodedata.category(c).startswith('C')).split())

def lines(name):
    return [s.split('\t') for s in (DATA/name).read_text('utf8').splitlines() if s and s[0]!='#']

def pack(name, payload):
    return (name, payload if isinstance(payload, bytes) else payload.encode('utf8'))

def compile_atlas():
    for key, expected in PIN.items():
        raw = (DATA/key).read_bytes()
        if hashlib.sha256(raw).hexdigest().upper() != expected:
            raise ValueError('Different release: '+key)
    admin={r[0]:r[1] for r in lines('admin1CodesASCII.txt')}
    countries={r[0]:r for r in lines('countryInfo.txt') if len(r)>16}
    zones={}
    for zone in ET.parse(DATA/'windowsZones.xml').iter('mapZone'):
        for key in zone.attrib['type'].split():
            zones[key]=zone.attrib['other']
    for a,b in [('Asia/Kolkata','Asia/Calcutta'),('Europe/Kyiv','Europe/Kiev'),('Asia/Kathmandu','Asia/Katmandu'),
                ('America/Nuuk','America/Godthab'),('America/Argentina/Buenos_Aires','America/Buenos_Aires'),
                ('Pacific/Chuuk','Pacific/Truk'),('Pacific/Pohnpei','Pacific/Ponape'),('Asia/Yangon','Asia/Rangoon'),
                ('Africa/Asmara','Africa/Asmera'),('Asia/Ho_Chi_Minh','Asia/Saigon'),('Atlantic/Faroe','Atlantic/Faeroe'),
                ('America/Argentina/Catamarca','America/Catamarca'),('America/Argentina/Cordoba','America/Cordoba'),
                ('America/Argentina/Jujuy','America/Jujuy'),('America/Argentina/Mendoza','America/Mendoza'),
                ('America/Indiana/Indianapolis','America/Indianapolis'),('America/Kentucky/Louisville','America/Louisville')]:
        if b in zones: zones.setdefault(a,zones[b])
    entries=[]
    metadata=[]
    def add(kind,id,name,alt,cc,lat,lon,rank=0,area='',tz='',region=''):
        if cc not in countries or not name or len(name)>80:return
        if not(-90<=float(lat)<=90 and -180<=float(lon)<=180):raise ValueError('out of bounds')
        record=[kind,id,name,alt if alt!=name else '',cc,lat,lon,rank,area,tz,region]
        metadata.append('\t'.join(cleaned(str(s)) for s in record))
    shapes={}
    for f in json.loads((DATA/'ne_50m_admin_0_countries.geojson').read_bytes())['features']:
        p=f['properties']; iso=p['ISO_A2_EH']; obj=f['geometry']
        if iso not in countries or p['ADM0_A3'] in ('IOA','ATC'): continue
        polygons=obj['coordinates'] if obj['type']=='MultiPolygon' else [obj['coordinates']]
        shapes.setdefault(iso,[]).extend([[[[round(x,3),round(y,3)] for x,y in line] for line in poly] for poly in polygons])
        if not any(s.startswith('C\t'+iso+'\t') for s in metadata):
            add('C',iso,countries[iso][4],p['NAME'],iso,p['LABEL_Y'],p['LABEL_X'],area=countries[iso][5])
    for iso in sorted(shapes):
        entries.append(pack(iso+'.json',json.dumps(shapes[iso],separators=(',',':'))))
    aliases={'Reykjavík':'Reykjavik','New York City':'New York','Roma':'Rome','Bengaluru':'Bangalore',
             'Köln':'Cologne','München':'Munich','Venezia':'Venice','Firenze':'Florence','Milano':'Milan',
             'Praha':'Prague','Lisboa':'Lisbon','Wien':'Vienna','København':'Copenhagen'}
    missing=set()
    with ZipFile(DATA/'cities15000.zip') as z:
        if z.getinfo('cities15000.txt').file_size>12000000:raise ValueError('index size')
        raw=io.TextIOWrapper(z.open('cities15000.txt'),encoding='utf8')
        for r in csv.reader(raw,delimiter='\t',quoting=csv.QUOTE_NONE):
            region,cc,tz=r[10],r[8],r[17]
            if tz not in zones:missing.add(tz)
            alt=aliases.get(r[1],r[2])
            if r[7]=='PPLC' and cc in countries and countries[cc][5] in r[3].split(','):
                alt=countries[cc][5]
            add('K' if r[7]=='PPLC' else 'P', r[0], r[1],alt,cc,r[4],r[5],r[14],
                admin.get(cc+'.'+region,''),tz,region)
    with (DATA/'airports.csv').open('r',encoding='utf-8-sig',newline='') as handle:
        for a in csv.DictReader(handle):
            if (a['type'] not in ('medium_airport','large_airport','small_airport') or
                a['scheduled_service']!='yes' or not re.fullmatch('[A-Z]{3}',a['iata_code'])): continue
            add('A',a['iata_code'],a['name'],a['ident'],a['iso_country'],a['latitude_deg'],a['longitude_deg'],
                area=a['municipality'],region=a['iso_region'].split('-')[-1])
    for kind in 'CKPA':
        print(kind, len([m for m in metadata if m[0]==kind]))
    print('IANA zones without a Windows alias',len(missing),sorted(missing)[:18])
    entries.append(pack('places.tsv','\n'.join(metadata)))
    entries.append(pack('names.tsv','\n'.join('\t'.join((r[0],r[1],r[4],r[5],r[16])) for r in countries.values())))
    entries.append(pack('zones.tsv','\n'.join(a+'\t'+b for a,b in sorted(zones.items()))))
    entries.append(pack('UNICODE-LICENSE.txt',(DATA/'LICENSE').read_bytes()))
    entries.append(pack('Sources.txt',(ROOT/'docs/ATLAS.md').read_bytes()))
    TARGET.mkdir(exist_ok=True)
    out=TARGET/'places.zip'
    with ZipFile(out,'w') as z:
        for name,content in entries:
            e=ZipInfo(name,(2026,12,19,0,0,0)); e.create_system=0
            z.writestr(e,content,compress_type=ZIP_DEFLATED,compresslevel=9)
    print(out.name,out.stat().st_size,hashlib.sha256(out.read_bytes()).hexdigest())

if __name__=='__main__':compile_atlas()
