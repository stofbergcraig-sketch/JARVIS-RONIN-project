import { build, stop } from 'esbuild-wasm';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const root=fileURLToPath(new URL('.', import.meta.url));
const manifest=JSON.parse(readFileSync(root+'package.json'));
for(const [pack,version] of Object.entries({...manifest.dependencies,...manifest.devDependencies})){
    if(JSON.parse(readFileSync(root+'node_modules/'+pack+'/package.json')).version!==version)
        throw Error('Unexpected scene dependency '+pack);
}
try {
    await build({absWorkingDir:root,entryPoints:['stage.js'],bundle:true,
        target:'es2020',format:'iife',legalComments:'inline',minify:true,outfile:'build/scene.js'});
    if(/getUserMedia|enumerateDevices|mediaDevices|requestSession\(["']immersive-ar/.test(readFileSync(root+'build/scene.js','utf8')))
        throw Error('Unexpected device code in bundle');
} finally { stop(); }
