"""Restore only pinned offline data for a Windows source build. No executable inputs."""
from pathlib import Path
import hashlib
import os
import re
import subprocess
import sys
import urllib.request

root = Path(__file__).resolve().parents[1]
cache = root / 'local' / 'offline'
core = root / 'core'
cache.mkdir(parents=True, exist_ok=True)
if sys.version_info < (3, 11):
    raise SystemExit('Python 3.11 or later is required to build offline resources.')
os.environ.update(GIT_TERMINAL_PROMPT='0', GCM_INTERACTIVE='Never')


def compile_data(generator, source):
    subprocess.run([sys.executable, '-I', '-B', str(root / 'scripts' / generator), str(source)],
                   cwd=root, check=True)


def words():
    path = cache / 'wordnet.zip'
    if not path.exists():
        url = 'https://raw.githubusercontent.com/nltk/nltk_data/gh-pages/packages/corpora/wordnet.zip'
        with urllib.request.urlopen(url, timeout=90) as response:
            data = response.read(12000000)
        if hashlib.sha256(data).hexdigest() != 'cbda5ea6eef7f36a97a43d4a75f85e07fccbb4f23657d27b4ccbc93e2646ab59':
            raise ValueError('Unexpected dictionary download')
        with path.open('xb') as output:
            output.write(data)
    compile_data('compile-wordnet.py', path)


def models():
    repo = cache / 'geometry.git'
    if not repo.exists():
        subprocess.run(['git', 'init', '--quiet', '--bare', str(repo)], check=True)
    ids = [s.split('\t')[3] for s in (core / 'surface-library.tsv').read_text(encoding='ascii').splitlines()]
    if len(ids) != 5297 or not all(re.fullmatch('[a-f0-9]{40}', s) for s in ids):
        raise ValueError('Invalid model inventory')
    git = ['git', '-C', str(repo), '-c', 'credential.helper=', '-c', 'protocol.version=2']
    check = subprocess.run(git + ['cat-file', '--batch-check=%(objecttype)'],
                           input=('\n'.join(ids)+'\n').encode(), stdout=subprocess.PIPE, check=True)
    missing = [oid for oid, kind in zip(ids, check.stdout.splitlines()) if kind != b'blob']
    for start in range(0, len(missing), 500):
        batch = missing[start:start+500]
        subprocess.run(git + ['fetch', '--no-recurse-submodules', '--no-write-fetch-head', '--no-tags',
                              '--no-auto-maintenance', '--stdin', 'https://github.com/Papyszoo/CC0-Public-Domain-Models.git'],
                       input=('\n'.join(batch)+'\n').encode(), check=True, timeout=180)
        print('Downloaded', start+len(batch), 'of', len(missing), 'geometry objects', flush=True)
    # Verify every file against the stronger per-object SHA-256 before parsing.
    compile_data('compile-surfaces.py', repo)


if __name__ == '__main__':
    words()
    models()
