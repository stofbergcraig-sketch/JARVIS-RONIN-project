import { AdditiveBlending, BufferAttribute, BufferGeometry, Vector3, ShaderMaterial, Points } from 'three';
import { $, node, choice, makeView, unit } from './view.js';

// Three-dimensional particle tide, lit from just behind the ridge.
// The environment has its own clock. In Sound the clock and height changes
// depend entirely on the meter in the native host, even on the low-power path.
const vertexShader=`
uniform float uTime, uLevel, uDrift, uDpi, uBands[24];
uniform vec3 uWarm, uCool;
varying vec3 vTint;
varying float vAlpha;
void main(){
    float u=position.x,v=position.y,s=position.z;
    float index=abs(u)*22.95;
    int ix=int(floor(index));
    float band=mix(uBands[ix],uBands[ix+1],fract(index));
    float crest=sin(u*6.5+v*2.+uTime*.69)*.078+sin(u*3.8-v*3.3-uTime*.84)*.095;
    float ripple=sin(u*14.+v*6.+uTime*.92)*.024;
    float rise=(.26*band+.058*uLevel)*(.67+.33*sin(v*2.1+u*14.+uTime));
    float loose=smoothstep(.72,1.,s);
    float air=loose*loose*(.04+uLevel*.42+uDrift*.15);
    float z=v*1.42;
    float y=-.155+crest+ripple+rise+air-.27*v*v-.029*(1.-v);
    vec4 eye=modelViewMatrix*vec4(u*3.64,y,z,1.);
    eye.x=u*(-eye.z)*(1.+.17*v)/projectionMatrix[0][0];
    gl_Position=projectionMatrix*eye;
    float rim=.5+.5*sin(u*5.+v*3.-uTime*.25);
    float light=pow(max(0.,1.-abs(2.5*u+.42*v)),2.);
    vec3 reflection=mix(uCool,uWarm,clamp(rim*.66+light,0.,1.));
    vTint=mix(reflection,vec3(1.,.96,.86),light*.53+band*.14);
    float ridge=pow(.5+.5*cos(v*41.+2.8*sin(5.*u+uTime)),5.);
    vAlpha=(.17+ridge*.37+.23*band+light*.31)*(.36+.64*s)*(1.-.85*abs(v))*(1.-loose*.45);
    gl_PointSize=(.76+1.32*s+.78*band+loose*1.63)*clamp(3./-eye.z,.65,1.65)*uDpi;
}`;
const fragmentShader=`
varying vec3 vTint;
varying float vAlpha;
void main(){
    float falloff=1.-smoothstep(.06,.5,length(gl_PointCoord-vec2(.5)));
    gl_FragColor=vec4(vTint,vAlpha*falloff);
}`;
const palettes=[
    ['Vesper',[255,171,67],[55,156,169]],
    ['Glacier',[144,241,255],[78,105,244]],
    ['Plum',[249,158,227],[117,78,253]]
];
function clock(ms){
    const s=Math.floor(ms/1000);
    return Math.floor(s/60)+':'+String(s%60).padStart(2,'0');
}
const labels={
    choose:['Choose a source','Open a WAV for a silent preview, or connect to the sound playing on your PC.'],
    track:['Silent WAV preview','The display follows your selected file. Nothing plays through your speakers.'],
    live:['Windows output connected','All sound is analysed locally. Pause to disconnect. Use your player to control the music.'],
    off:['Disconnected','No audio is being analysed. Choose a source to begin again.'],
    paused:['Analysis paused','The source has been released. Play to reconnect or continue the preview.'],
    end:['Preview complete','The file is closed. Choose a source to begin again.'],
    changed:['File changed','Choose the file again to inspect the current version.'],
    unavailable:['Output unavailable','No connection. Check your Windows playback device, or choose a WAV.'],
    bad:['Unable to open this track','Choose a local PCM 16-bit, 24-bit or 32-bit float WAV up to 256 MiB.']
};
const rgb=values=>values.map(n=>n/255);
export function resonance(host,{ambient}){
    document.body.dataset.immersive=ambient?'environment':'music';
    const view=makeView(host,{fov:32,pan:false,software:host.eco});
    const {root,renderer,controls}=view;
    view.look(0,0,3.25);
    controls.enabled=false;view.fixed=true;
    root.setAttribute('aria-label',ambient?'Animated wallpaper preview':'Local sound analysis');
    const sky=node('div','','nocturne');
    sky.append(node('div','','sun'),node('div','','orbit'),node('div','','dusk'));
    const stars=node('div','','dust');
    let seed=37161;
    function next(){seed=(seed*16807)%2147483647;return seed/2147483647}
    for(let i=0;i<103;i++){
        const dot=node('i');dot.style.left=(next()*100)+'%';dot.style.top=(next()*85)+'%';
        dot.style.opacity=.12+.76*next();stars.append(dot);
    }
    sky.prepend(stars);root.prepend(sky);
    for(const id of ['mute','skip','time','replay','reset','parts'])$(id).hidden=true;
    const tone=choice('Vesper',()=>colours((palette+1)%palettes.length));
    tone.title='Change the colour of this view';
    const input=node('div','','sources row');
    if(!ambient){
        input.append(choice('Open WAV',()=>host.send('track')),choice('Connect output',()=>host.send('output')));
        $('transport').prepend(input);
    }
    $('tools').append(tone);
    const strip=node('div','','levels');
    strip.setAttribute('aria-hidden','true');
    if(!ambient){for(let i=0;i<24;i++)strip.append(node('i'));root.append(strip)}
    const levels=new Float32Array(24),targets=new Float32Array(24);
    const u={uTime:{value:2.5},uLevel:{value:0},uBands:{value:levels},uDrift:{value:+ambient},
        uDpi:{value:1},uWarm:{value:new Vector3()},uCool:{value:new Vector3()}};
    let palette=0,mode='choose',goal=0,dirty=false;
    function colours(index){
        palette=index;
        const [name,hot,cool]=palettes[index];
        tone.textContent=name+'  ◦';
        tone.setAttribute('aria-label','Palette '+name+'. Change colours');
        root.style.setProperty('--ember',hot.join(' '));root.style.setProperty('--ocean',cool.join(' '));
        u.uWarm.value.set(...rgb(hot));u.uCool.value.set(...rgb(cool));
        view.redraw();
    }
    colours(0);
    if(renderer){
        const positions=new Float32Array(512*146*3);
        let i=0;
        for(let j=0;j<146;j++)for(let k=0;k<512;k++){
            positions[i++]=(k+.5+next()*.23)/256-1;
            positions[i++]=(j+.5)/73-1;positions[i++]=next();
        }
        const plane=new BufferGeometry();
        plane.setAttribute('position',new BufferAttribute(positions,3));
        const shader=new ShaderMaterial({uniforms:u,vertexShader,fragmentShader,transparent:true,depthWrite:false,
            blending:AdditiveBlending,depthTest:false});
        const sea=new Points(plane,shader);sea.frustumCulled=false;view.scene.add(sea);
    }
    view.onSize=()=>{
        u.uDpi.value=Math.max(.78,renderer?.getPixelRatio()||1);
        if(host.still){levels.fill(0);u.uLevel.value=0;sky.style.setProperty('--scale','1');}
        view.redraw();
    };
    view.software=(ctx,w,h)=>{
        const [ ,hot,cool]=palettes[palette],t=u.uTime.value;
        ctx.globalCompositeOperation='lighter';
        const gradient=ctx.createLinearGradient(0,0,w,0);
        gradient.addColorStop(0,'rgb('+cool.join(' ')+')');gradient.addColorStop(.51,'rgb('+hot.join(' ')+')');
        gradient.addColorStop(1,'rgb('+cool.join(' ')+')');ctx.strokeStyle=gradient;
        ctx.lineWidth=1.1;
        for(let j=-25;j<=25;j++){
            const v=j/25;ctx.beginPath();
            for(let k=0;k<=220;k++){
                const x=k/220,s=(x-.5)*1.5,frequency=Math.min(22.99,Math.abs(s)*25);
                const a=Math.floor(frequency);
                const band=levels[a]+(frequency-a)*(levels[a+1]-levels[a]);
                const swell=.048*Math.sin(s*7+v*2+t*.69)+.06*Math.sin(s*4-v*3.3-t*.84);
                const y=.585+.17*v*v-swell-.16*band*(.75+.25*Math.cos(7*v+s));
                ctx.lineTo(w*x,y*h);
            }
            ctx.globalAlpha=.06+.08*(1-Math.abs(v))+.05*Math.sin(9*v);
            ctx.stroke();
        }
        ctx.globalAlpha=1;ctx.globalCompositeOperation='source-over';
    };
    view.animate=dt=>{
        dirty=false;
        if(!host.playing||host.still)return false;
        const blend=1-Math.exp(-dt*10);
        u.uLevel.value+=(goal-u.uLevel.value)*blend;
        for(let i=0;i<24;i++){
            levels[i]+=(targets[i]-levels[i])*blend;
            if(Math.abs(targets[i]-levels[i])>.003)dirty=true;
        }
        u.uTime.value+=dt*(ambient ? .43 : 1.65*u.uLevel.value);
        if(!ambient)sky.style.setProperty('--scale',1+.14*u.uLevel.value);
        return true;
    };
    view.animating=()=>host.playing&&!host.still&&(ambient||dirty||u.uLevel.value>.003);
    view.size();
    function indication(){
        $('shot').textContent=ambient?'Wallpaper preview':mode==='live'?'Windows output':mode==='track'?'WAV analysis':'Local audio';
        $('cue').textContent='';
        if(ambient){$('fraction').hidden=true;$('legend').textContent='';return}
        const active=mode==='live'||mode==='track';
        $('toggle').disabled=!active&&mode!=='paused';
        $('stop').disabled=$('toggle').disabled;
        $('title').textContent=labels[mode][0];$('line').textContent=labels[mode][1];
        $('fraction').textContent=mode==='live'?'Listening to output':'';
        $('legend').textContent='';
        root.dataset.source=mode;
        if(!active){
            u.uLevel.value=goal=0;targets.fill(0);levels.fill(0);
            sky.style.setProperty('--scale','1');root.dataset.peak='0';
            for(const line of strip.children)line.style.transform='scaleY(0)';
            view.redraw();
        }
    }
    function control(key,value){
        if(ambient)return;
        if(key==='source'&&Object.hasOwn(labels,value)){mode=value;indication();return}
        if(key!=='levels'||!host.playing||value?.bands?.length!==24)return;
        root.dataset.peak=String(value.peak);
        for(let i=0;i<24;i++){
            targets[i]=unit(value.bands[i]/100);
            strip.children[i].style.transform='scaleY('+targets[i]+')';
        }
        goal=unit(value.level/100);
        if(host.still){levels.fill(0);u.uLevel.value=0;}
        $('legend').textContent=goal?'Peak  '+value.peak+' Hz':'No signal';
        if(value.duration)$('fraction').textContent=clock(value.time)+' / '+clock(value.duration);
        if(!host.still && (goal||u.uLevel.value>.002||dirty))view.redraw();
    }
    return {view,control,shot:indication,
        transport(playing,ended){
            $('cue').textContent='';
            if(ambient&&ended){u.uTime.value=2.5;view.redraw()}
        },
        dispose(){input.remove();tone.remove();view.dispose()}
    };
}
