import { $, node, choice, press } from './view.js';
function clock(ms){
    const s=Math.max(0,Math.floor(ms/1000));
    const pad=x=>String(x).padStart(2,'0');
    return (s<3600?'':Math.floor(s/3600)+':')+pad(Math.floor(s/60)%60)+':'+pad(s%60);
}
export function captions(host,{translating,language,available,pack}){
    document.body.dataset.immersive='captions';
    const root=$('viewport');
    root.setAttribute('aria-label','Local captions');
    for(const id of ['mute','parts','reset','skip','eco','reduce'])$(id).hidden=true;
    const area=node('div','','subtitles');
    const mode=node('small','On this PC');
    const words=node('div','','subtitle-words');
    words.setAttribute('role','status');words.setAttribute('dir','auto');
    const meter=node('div','','speaker-bars');
    for(let n=0;n<24;n++)meter.append(node('i'));
    const actions=node('div','','row caption-actions');
    const lang=node('select');
    lang.title='Source language. Choose Spanish or English to translate timed subtitles.';
    lang.setAttribute('aria-label',lang.title);
    for(const [id,name] of Object.entries({auto:'Detect language',en:'English',es:'Spanish',fr:'French',de:'German',it:'Italian',pt:'Portuguese',nl:'Dutch',ja:'Japanese',zh:'Chinese',ru:'Russian'})){
        if(!available && id!=='en' && id!=='es')continue;
        const option=node('option',name);option.value=id;lang.append(option);
    }
    const choose=choice(available?'Open subtitles or WAV':'Open subtitles',()=>host.send('subtitles',lang.value));
    const translate=choice('WAV to English',()=>host.send('translate',lang.value));
    translate.id='translate';
    lang.value=available||language!=='auto'?language:'es';
    function select(){
        const textPack=pack&&(lang.value==='es'||lang.value==='en');
        translate.hidden=lang.value==='en'&&!pack;
        translate.textContent=textPack?(lang.value==='es'?'To English':'To Spanish'):'WAV to English';
        translate.title=textPack?'Choose timed subtitles or a WAV for offline translation':'Choose speech in a WAV file';
    }
    lang.addEventListener('change',select);select();
    (translating&&(available||pack)?translate:choose).className='default-file';
    actions.append(choose);
    if(available||pack)actions.append(lang,translate);
    const original=choice('Original',()=>host.send(original.getAttribute('aria-pressed')==='true'?'translated':'original'));
    original.id='original';original.hidden=true;
    const align=node('div','','row caption-sync');
    const offset=node('output','0.00 s');
    function adjust(shift){offset.value=(shift>0?'+':'')+(shift/1000).toFixed(2)+' s'}
    const follow=choice('Follow player',()=>host.send('follow'));follow.id='follow';
    const pin=choice('Pin captions',()=>host.send(pin.getAttribute('aria-pressed')==='true'?'unpin':'pin'));pin.id='pin';
    const early=choice('− ¼ s',()=>host.send('earlier')),late=choice('+ ¼ s',()=>host.send('later'));
    early.title='Show subtitles earlier';late.title='Show subtitles later';
    align.append(follow,pin,original,early,offset,late);
    area.append(mode,words,meter,actions,align);root.append(area);
    let total=0,source='';
    function position(time){
        $('time').value=total?Math.min(1000,1000*time/total):0;
        $('time').setAttribute('aria-valuetext',clock(time));
        $('fraction').textContent=total?clock(time)+' / '+clock(total):'';
    }
    function status(state,text){
        root.dataset.status=state;
        const empty=state==='empty',busy=state==='reading';
        if(empty||busy){
            total=0;source='';position(0);adjust(0);
            mode.textContent=busy?'Working locally':'Local files';
            original.hidden=true;
            words.textContent=busy?text:translating?'Choose a file to translate':'Choose a caption source';
            $('shot').textContent=busy?'On this PC':'No media connected';
            $('title').textContent=busy?'Generating captions':'Subtitles stay on this PC';
            $('line').textContent=text;
            meter.hidden=false;
        }else{
            mode.textContent='Paused';
            $('line').textContent=text;
        }
        choose.disabled=lang.disabled=translate.disabled=busy;
        align.hidden=empty||busy;
        pin.disabled=state!=='showing';press('pin',false);pin.textContent='Pin captions';
        for(const id of ['toggle','replay','time'])$(id).disabled=empty||busy;
        $('stop').disabled=empty;
    }
    function shot(){
        if(pack && translating){
            status('empty','Choose the source language. English and Spanish support timed subtitles'+(available?' and WAV. Other languages require WAV.':'.'));
            return;
        }
        status('empty',available?
            'Open timed SRT or WebVTT subtitles. For speech, choose a mono or stereo WAV up to 20 minutes.':
            'Choose timed SRT or WebVTT subtitles. Local WAV recognition is unavailable.');
    }
    function control(key,v){
        if(key==='subtitleStatus'){status(v.state,v.text);return}
        if(key==='shift'){adjust(v);return}
        if(key==='subtitleReady'){
            source=v.source;total=v.duration;
            status('showing','');position(0);
            original.hidden=!v.bilingual;press('original',false);original.textContent='Original';
            $('shot').textContent=v.count+(v.count===1?' cue':' cues');
            $('title').textContent=source;
            meter.hidden=true;words.textContent='';
            return;
        }
        if(key==='subtitleLanguage'){
            source=v.source;
            $('title').textContent=source;
            press('original',v.original);
            original.textContent=v.original?'Translation':'Original';
            words.textContent=v.text||'…';
            return;
        }
        if(key!=='subtitle'||!source)return;
        root.dataset.status=v.label==='Paused'?'paused':'showing';
        mode.textContent=v.label;
        if(words.textContent!==(v.text||'…')){
            words.textContent=v.text||'…';
            words.scrollTop=0;
        }
        position(v.time);adjust(v.shift);
        press('follow',v.follow);follow.textContent=v.follow?'Use preview':'Follow player';
        pin.disabled=!host.playing;press('pin',v.pin);pin.textContent=v.pin?'Unpin':'Pin captions';
        $('line').textContent=(source.includes('automatic')?'Check names and numbers. ':'')+
            (v.follow?'Using the current player clock. Change timing in quarter seconds.':'Preview is silent. Follow player uses the current Windows playback time.');
    }
    return {shot,control,dispose(){
        $('eco').hidden=$('reduce').hidden=false;
        area.remove();
    }};
}
