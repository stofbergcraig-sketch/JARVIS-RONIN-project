"""Rebuild the bundled English questions without installing or running npm code.

Input: https://registry.npmjs.org/open-quiz-bank/-/open-quiz-bank-1.0.1.tgz
Data: CC0-1.0, https://github.com/tamino-martinius/node-open-quiz-bank
The package's src/data/LICENSE covers the question data. Only the English
questions, accepted answers and topic labels are imported.
"""
import ast
import base64
import hashlib
from pathlib import Path
import re
import sys
import tarfile

EXPECTED = "EJpej44ZmFItH0Zz/jS1moZVEsMxqA71LSSLEy55O6IbhWikdk6ylKThILHeknTaacfqQivRWbJUeJ11/fr2Lg=="
SKIP = re.compile(
    r"\b(?:nowadays|today|currently|current|presently|latest|recent|as of|world record|"
    r"at present|last year|this year|lyrics?|line of the song|this picture|pictured|"
    r"these|following|below|either|which one|of them|our country|in this country|"
    r"how many people|population|most populated|highest grossing|highest-grossing|"
    r"most recent|oldest living|most popular|best selling|most visited|most widely|"
    r"our city|here in|our state|such as|your country|your town|in your|the options)\b", re.I)


def literal(row, key):
    match = re.search(r"\b" + key + r":\s*((?:'.*?'|\".*?\"|\[.*?\])),\s*\w+:", row, re.S)
    if not match:
        raise ValueError("Unrecognised quiz bank format")
    return ast.literal_eval(match[1])


def extract(path):
    if hashlib.sha512(path.read_bytes()).digest() != base64.b64decode(EXPECTED):
        raise ValueError("Expected open-quiz-bank 1.0.1 with its published SHA512")
    prompts = {}
    with tarfile.open(path) as archive:
        assert b"CC0 1.0" in archive.extractfile("package/src/data/LICENSE").read()
        for entry in archive:
            if not re.fullmatch("package/src/data/en/[a-z]+.ts", entry.name):
                continue
            topic = Path(entry.name).stem
            text = archive.extractfile(entry).read().decode("utf-8")
            for row in re.split(r"\bid:\s*'en-", text)[1:]:
                q, a = (literal(row, key).strip() for key in ("prompt", "answer"))
                tags = " ".join(dict.fromkeys([topic] + literal(row, "tags")))
                if not q.endswith("?") or len(q) > 160 or len(a) > 80 or SKIP.search(q):
                    continue
                if not a or a.lower() in ("yes", "no", "true", "false") or "http" in q:
                    continue
                if any(not c.isprintable() for c in tags + q + a):
                    continue
                key = re.sub(r"\W+", " ", q.lower()).strip()
                if key in prompts and prompts[key][2] != a:
                    raise ValueError("Conflicting answers: " + q)
                prompts[key] = (tags, q, a)
    return sorted(prompts.values())


if __name__ == "__main__":
    questions = extract(Path(sys.argv[1]))
    if len(questions) < 2500:
        raise ValueError("Not enough eligible questions")
    out = Path(__file__).resolve().parent.parent / "core" / "trivia.tsv"
    out.write_bytes("".join("\t".join(row) + "\n" for row in questions).encode("utf-8"))
    print(len(questions), "questions", hashlib.sha256(out.read_bytes()).hexdigest())
