import { $, node, requireValue, press, unit, easeCSS } from './view.js';
import { assembly } from './assembly.js';

import { diagram } from './diagram.js';
import { earth } from './earth.js';
import { comparison } from './comparison.js';
import { resonance } from './resonance.js';
import { captions } from './captions.js';
import { files } from './files.js';
const engines={assembly,diagram,earth,comparison,signal:resonance,environment:resonance,captions,files};
const bridge=window.chrome?.webview;
const operations=new Set(['scene_start','load_asset','display_cards','camera_move','annotate','highlight',
    'animate_explode','xray','progress','narrate','pause','resume','stop','clear']);
let lastPose=null,current=null,serial=0,scrub=false;
const send=(command,value='')=>bridge?.postMessage(['1',current?.id??'',command,String(value)].join('|'));
const status=text=>{ $('message').textContent=text;$('message').hidden=!text };
function inspect(visible){
    $('inspect').hidden=!visible;
    $('parts').setAttribute('aria-expanded',String(visible));
    if(visible)$('inspect').scrollTop=0;
}
function state(playing,ended=false){
    if(!current)return;
    current.playing=playing;
    $('toggle').textContent=playing?'Pause':ended?'Replay':'Play';
    $('toggle').setAttribute('aria-pressed',String(playing));
    $('frame').dataset.state=playing?'playing':ended?'stopped':'paused';
    current.engine?.transport?.(playing,ended);
    if(playing)current.engine?.view?.redraw();
}
function dispose(){
    serial++;
    const old=current;current=null;
    if(old)lastPose=old.engine?.pose?{kind:old.kind,eye:old.engine.pose()}:null;
    old?.abort.abort();old?.engine?.dispose();
    $('items').replaceChildren();$('details').replaceChildren();$('viewport').replaceChildren();
    $('label').hidden=true;$('legend').textContent='';$('cue').textContent='';
    $('manual').hidden=true;$('xray').hidden=true;$('scan').hidden=true;$('parts').hidden=false;
    $('inspect-title').textContent='Parts';$('parts').textContent='Inspect';
    $('shot').textContent=$('title').textContent=$('line').textContent='';
    $('source').textContent=$('credit').textContent='';
    $('viewport').setAttribute('aria-label','Interactive view. Drag to orbit. Right drag to pan. Scroll to zoom.');
    for(const key of Object.keys($('viewport').dataset))delete $('viewport').dataset[key];
    $('viewport').removeAttribute('data-backend');
    $('time').value=0;scrub=false;inspect(false);
    $('time').style.removeProperty('--level');
    for(const id of ['skip','replay','reset','mute','toggle','stop','time','fraction'])$(id).hidden=false;
    for(const id of ['replay','toggle','stop','time'])$(id).disabled=false;
    delete document.body.dataset.immersive;
    delete document.body.dataset.scene;
}
function error(){
    if(!current || current.failed)return;
    current.failed=true;
    status('The scene could not be drawn. Close the view and try a smaller asset.');
    send('failure');
}
function options(){
    document.body.classList.toggle('still',current.still);
    press('eco',current.eco);press('reduce',current.still);
    press('mute',current.muted);
    $('mute').textContent=current.muted?'Unmute':'Mute';
    current.engine?.motion?.(current.still);
    current.engine?.view?.size();
}
function create(id,s){
    requireValue(Object.hasOwn(engines,s.kind)&&Array.isArray(s.steps)&&s.steps.length>0&&s.steps.length<=64);
    requireValue(s.features.every(x=>operations.has(x)));
    dispose();
    document.body.dataset.scene=s.kind;
    const pose=lastPose?.kind===s.kind?lastPose.eye:undefined;
    lastPose=null;status('Preparing the view…');
    let frames=0,previous=0;
    const times=[];
    current={
        id,previous:pose,steps:s.steps,features:new Set(s.features),title:s.title,kind:s.kind,
        abort:new AbortController(),assets:new Set(),engine:null,playing:false,
        eco:s.eco,still:s.reduced,muted:s.muted,index:0,
        manual(){if(this.playing){state(false);send('pause')}},
        select(key){send('select',key)},
        inspect,send,
        url(key){
            requireValue(this.assets.has(key)&&/^[a-z][a-z0-9_-]{0,47}$/.test(key));
            return '/asset/'+this.id+'/'+key;
        },
        painted(t,info){
            if(previous&&t-previous<220){
                if(times.length===600)times.shift();
                times.push(t-previous);
            }
            previous=t;frames++;
            if(frames===1||frames%15===0){
                $('viewport').dataset.frames=frames;
                $('viewport').dataset.p95=times.length?times.slice().sort((a,b)=>a-b)[Math.ceil(times.length*.95)-1].toFixed(2):'';
                $('viewport').dataset.triangles=info?.render.triangles||0;
            }
        },
        fallback(){if(this===current&&!this.abort.signal.aborted)error()}
    };
    $('category').textContent='RONIN   /   '+({assembly:'Workshop',diagram:'Concepts',earth:'Atlas',comparison:'Comparisons',signal:'Sound',environment:'Environment',captions:'Subtitles',files:'Documents'})[s.kind];
    $('subject').textContent=$('subject').title=s.title;
    $('source').textContent=$('source').title=s.source;
    $('credit').textContent=$('credit').title=s.credit;
    state(false);options();
}
async function load(ids){
    const stamp=serial,self=current;
    try{
        requireValue(Array.isArray(ids)&&ids.length<=20&&ids.includes('data'));
        self.assets=new Set(ids);
        const response=await fetch(self.url('data'),{signal:self.abort.signal,credentials:'omit',redirect:'error',cache:'no-store'});
        requireValue(response.ok);
        const data=await response.json();
        if(stamp!==serial)return;
        self.engine=await engines[self.kind](self,data);
        if(stamp!==serial){self.engine.dispose();return}
        // The first WebGL shader compilation can take several hundred milliseconds.
        // Hold narration until the view has actually painted its first geometry.
        if(self.engine.view && !document.hidden)await new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r)));
        if(stamp!==serial)return;
        status('');
        if(!self.still&&!self.eco)$('viewport').animate([{opacity:.74},{opacity:1}],{duration:310,easing:easeCSS});
        send('loaded');
    }catch{if(stamp===serial)error()}
}
function position(value){
    if(!scrub)$('time').value=1000*(current.index+unit(value))/current.steps.length;
    $('time').style.setProperty('--level',$('time').valueAsNumber/10+'%');
    $('time').setAttribute('aria-valuetext',current.steps[current.index]);
    current.engine?.progress?.(unit(value));
}
function receive({data:m}){
    try{
        if(m?.version!==1 || !/^[a-f0-9]{32}$/.test(m.scene))return;
        if(m.command){
            if(m.scene!==current?.id)return;
            if(m.command==='inspect')inspect(true);
            else if(m.command==='reset'){current.manual();current.engine?.reset?.()}
            else if(m.command==='xray'&&!$('xray').hidden)$('xray').click();
            else if(m.command==='full')$('full').setAttribute('aria-label',m.value?'Exit full screen':'Full screen');
            else current.engine?.control?.(m.command,m.value);
            return;
        }
        requireValue(Array.isArray(m.events)&&m.events.length<=16);
        const events=Object.create(null);
        for(const {op,data} of m.events){
            requireValue(operations.has(op)&&!Object.hasOwn(events,op));
            events[op]=data;
        }
        if(events.scene_start)create(m.scene,events.scene_start);
        if(m.scene!==current?.id)return;
        requireValue(Object.keys(events).every(op=>current.features.has(op)));
        if('clear' in events){dispose();return}
        if(events.load_asset){load(events.load_asset.ids);return}
        if(events.display_cards){
            const {index,title}=events.display_cards;
            requireValue(index>=0 && current.steps[index]===title && !!current.engine);
            current.index=index;
            $('shot').textContent=(current.kind==='assembly'?'Step ':'Chapter ')+String(index+1).padStart(2,'0');
            $('fraction').value=(index+1)+' / '+current.steps.length;
            $('title').textContent=title;
            $('line').textContent=events.annotate.caption;
            $('line').scrollTop=0;
            current.engine.shot(events);
            position(events.display_cards.position);
        }
        if(events.resume){state(true);position(events.resume.time)}
        if(events.pause){state(false);position(events.pause.time)}
        if(events.progress&&current.index===events.progress.index)position(events.progress.time);
        if(events.narrate){
            current.muted=events.narrate.muted;
            $('cue').textContent=events.narrate.active?'Narration':current.muted?'Muted':'';
            press('mute',current.muted);$('mute').textContent=current.muted?'Unmute':'Mute';
        }
        if(events.stop){state(false,true);if(events.stop.finished)position(1)}
    }catch{error()}
}
$('parts').onclick=()=>inspect($('inspect').hidden);
$('close-sidebar').onclick=()=>{inspect(false);$('parts').focus()};
$('reset').onclick=()=>{if(current){current.manual();current.engine?.reset?.()}};
for(const id of ['skip','replay','mute','stop','full','clear'])$(id).onclick=()=>send(id);
$('toggle').onclick=()=>send(current?.playing?'pause':'play');
$('eco').onclick=()=>{if(current){current.eco=!current.eco;options()}};
$('reduce').onclick=()=>{if(current){current.still=!current.still;options()}};
$('time').oninput=e=>{
    if(!current?.engine)return;
    e.target.style.setProperty('--level',e.target.valueAsNumber/10+'%');
    scrub=true;current.manual();
    send('seek',Math.round(e.target.valueAsNumber));
};
$('time').onchange=()=>{scrub=false};
document.addEventListener('keydown',e=>{
    if(!current||e.altKey||e.ctrlKey||e.metaKey)return;
    if(e.key==='Escape'){
        if(!$('inspect').hidden)inspect(false);
        else send('escape');
        e.preventDefault();return;
    }
    if(e.target.matches('select,input:not([type=range]),textarea')||(e.target.matches('button')&&e.key===' '))return;
    const id=({f:'full',m:'mute',r:'reset',i:'parts',n:'skip',' ':'toggle'})[e.key.toLowerCase()];
    if(id&&!$(id).hidden){if(!e.repeat)$(id).click();e.preventDefault()}
    else if(current.engine?.key?.(e))e.preventDefault();
});
document.addEventListener('visibilitychange',()=>{if(!document.hidden)current?.engine?.view?.redraw()});
window.addEventListener('error',error);
window.addEventListener('unhandledrejection',error);
window.addEventListener('pagehide',dispose);
bridge?.addEventListener('message',receive);
send('ready');
