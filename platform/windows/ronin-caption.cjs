// RONIN local subtitle translator. Fixed files, no URLs, no shell or HTML.
// See docs/CAPTIONS.md for model versions, API sources and attribution.
'use strict';
const fs = require('node:fs');
const load = require('./bergamot.cjs');
const empty = () => {};

async function translate() {
    const input = fs.readFileSync(0);
    if (input.length > 2_097_152) throw new Error();
    const {pair, lines} = JSON.parse(input.toString('utf8'));
    if ((pair !== 'esen' && pair !== 'enes') || !Array.isArray(lines) ||
        lines.length > 16000 || !lines.every(line => typeof line === 'string' && line.trim() && line.length <= 900))
        throw new Error();
    const wasmBinary = fs.readFileSync('bergamot-translator.wasm');
    const lib = await new Promise((resolve, reject) => {
        const runtime = load({
            wasmBinary, INITIAL_MEMORY: 41943040, print:empty, printErr:empty,
            onAbort:reject, onRuntimeInitialized:() => queueMicrotask(() => resolve(runtime))
        });
    });
    const alloc = (path, align) => {
        const bytes = fs.readFileSync(path);
        const memory = new lib.AlignedMemory(bytes.length, align);
        memory.getByteArrayView().set(bytes);
        return memory;
    };
    const model = alloc('model.' + pair + '.intgemm.alphas.bin', 256);
    const shortlist = alloc('lex.50.50.' + pair + '.s2t.bin', 64);
    const lexicon = new lib.AlignedMemoryList();
    lexicon.push_back(alloc('vocab.spm', 64));
    const config = [
        'beam-size: 1', 'normalize: 1.0', 'word-penalty: 0', 'max-length-break: 128',
        'mini-batch-words: 512', 'workspace: 96', 'max-length-factor: 2.0',
        'skip-cost: true', 'cpu-threads: 0', 'quiet: true', 'quiet-translation: true',
        'gemm-precision: int8shiftAlphaAll', 'alignment: soft',''
    ].join('\n');
    const translator = new lib.TranslationModel(pair.slice(0,2),pair.slice(2),config,model,shortlist,lexicon,null);
    const service = new lib.BlockingService({cacheSize:0});
    for (let i = 0; i < lines.length; i += 16) {
        const messages = new lib.VectorString();
        const opts = new lib.VectorResponseOptions();
        for (const item of lines.slice(i,i+16)) {
            messages.push_back(item);
            opts.push_back({html:false, alignment:false, qualityScores:false});
        }
        const result = service.translate(translator, messages, opts);
        if (result.size() !== messages.size()) throw new Error();
        for (let j = 0; j < result.size(); j++) {
            const answer = result.get(j);
            const text = answer.getTranslatedText().trim();
            if (!text || text.length > 900) throw new Error();
            fs.writeSync(1, Buffer.from(JSON.stringify(text) + '\n','utf8'));
            answer.delete();
        }
        result.delete();
        messages.delete();
        opts.delete();
    }
}
translate().catch(() => { process.exitCode = 1; });
