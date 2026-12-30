import {
    BufferGeometry, Float32BufferAttribute, Vector3, Box3, Mesh, DirectionalLight, HemisphereLight,
    MeshStandardMaterial, MeshBasicMaterial, PlaneGeometry, DoubleSide, CanvasTexture, SRGBColorSpace,
    EdgesGeometry, LineBasicMaterial, LineSegments,
    EquirectangularReflectionMapping, MathUtils, Color
} from 'three';
import { toCreasedNormals } from 'three/addons/utils/BufferGeometryUtils.js';
import { $, node, requireValue, choice, press, makeView, paintMesh, smooth, unit, ease, pace, easeCSS } from './view.js';

const finishes={
    brass:[0xe2ac58,.8,.26],titanium:[0xd3d7da,.87,.24],
    aluminium:[0xc4cbd3,.73,.38],copper:[0xbf6e41,.76,.26],graphite:[0x515861,.55,.32],
    lacquer:[0xc92937,.47,.225]
};
function lightStudio(scene){
    scene.add(new HemisphereLight(0xfffff5,0xc9b99e,1.34));
    for(const [color,x,y,z,level] of [[0xfff1d1,3,5,1,2.8],[0xd8ebff,-4,1,-2,3.25],
        [0xffc370,1,-2,-3,1.45],[0xd5e6fb,-1,1,5,1.5]]){
        const l=new DirectionalLight(color,level);l.position.set(x,y,z);scene.add(l);
    }
    // Reflect the long white softboxes and narrow bronze strips around the
    // model. This environment is made in memory and has no external HDR file.
    const s=node('canvas');s.width=512;s.height=256;
    const g=s.getContext('2d');
    const ramp=g.createLinearGradient(0,0,0,256);
    for(const [at,col] of [[0,'#acb3ba'],[.24,'#3f4246'],[.44,'#25282f'],[.6,'#373530'],[.9,'#767878'],[1,'#373737']]) ramp.addColorStop(at,col);
    g.fillStyle=ramp;g.fillRect(0,0,512,256);
    for(const [x,y,w,h,c] of [[4,46,95,21,'#ffffff'],[118,80,22,121,'#f1e0c2'],[191,120,172,9,'#ffffff'],
        [257,6,64,75,'#d6dfff'],[367,77,9,98,'#f5be77'],[394,72,75,48,'#ffffff'],[278,154,80,46,'#1a1e25'],[40,188,120,8,'#e7ecff']]){
        g.fillStyle=c;g.fillRect(x,y,w,h);
    }
    // A grazing strip across the cut faces. Its reflection moves with the
    // orbit rather than baking a highlight into the material of each part.
    g.save();g.translate(185,151);g.rotate(.46);
    const strip=g.createLinearGradient(0,-30,0,40);
    for(const [p,c] of [[0,'#151a22'],[.36,'#657486'],[.52,'#f8f6ed'],[.65,'#fffefa'],[.66,'#202835'],[1,'#0d1014']])
        strip.addColorStop(p,c);
    g.fillStyle=strip;g.fillRect(-44,-30,88,70);g.restore();
    const env=new CanvasTexture(s);
    env.mapping=EquirectangularReflectionMapping;env.colorSpace=SRGBColorSpace;scene.environment=env;
    const b=node('canvas');b.width=b.height=128;
    const bg=b.getContext('2d'),fade=bg.createRadialGradient(64,64,0,64,64,64);
    fade.addColorStop(0,'#000e');fade.addColorStop(.5,'#0006');fade.addColorStop(1,'#0000');
    bg.fillStyle=fade;bg.fillRect(0,0,128,128);
    const shade=new Mesh(new PlaneGeometry(1,1),new MeshBasicMaterial({map:new CanvasTexture(b),transparent:true,depthWrite:false}));
    shade.rotation.x=-Math.PI/2;scene.add(shade);
    return shade;
}

// Drive only the worker's named pair of gear meshes. The same scene clock
// drives scrubbing, speech and camera motion. Imported solids stay still.
function gearTrain(byId){
    const wheels=['inpinion','counter','outpinion','driven'].map(id=>byId.get(id));
    if(wheels.some(m=>!m?.userData.teeth))return null;
    const shafts=['input','transfer','transfer','output'].map(id=>byId.get(id));
    if(shafts.some((shaft,i)=>!shaft || wheels[i].userData.parent!==shaft.userData.id ||
        shaft.userData.axle?.length!==3 || !shaft.userData.axle.every(Number.isFinite)))return null;
    const [a,b,c,d]=wheels.map(m=>m.userData.teeth);
    const ratio=[1,-a/b,-a/b,(a*c)/(b*d)];
    // Use the source shaft axis, independent of radial tessellation density.
    for(const shaft of shafts)shaft.pivot=new Vector3(...shaft.userData.axle);
    wheels.forEach((wheel,i)=>{wheel.pivot=shafts[i].pivot});
    let last=0;
    return {
        reduction:1/ratio[3],
        turn(progress){
            // Two input turns. Both large wheels have six symmetric openings.
            // End on the exact source transform before any parts separate.
            const turns=progress>=1?0:progress*2;
            if(turns===last)return false;
            last=turns;
            for(let i=0;i<wheels.length;i++){
                const angle=turns*2*Math.PI*ratio[i];
                wheels[i].rotation.y=angle;
                shafts[i].rotation.y=angle;
            }
            const display=$('viewport').dataset;
            display.drive=wheels.map(w=>w.rotation.y.toFixed(6)).join(',');
            return true;
        }
    };
}

export function assembly(host,data){
    requireValue(Array.isArray(data.parts)&&data.parts.length&&data.parts.length<=256);
    const view=makeView(host,{fov:26}),{scene,camera,controls}=view;
    const shade=lightStudio(scene),meshes=[],byId=new Map();
    const keys=new Map(),hidden=new Set();
    const union=new Box3(),box=new Box3();
    let selected='',isolated='',factor=0,xray=false,manual=false,move=null;
    let at={yaw:64,pitch:18,zoom:1};
    // Pick the original solids, never the rim. No outline pass on large
    // imports, low-power devices or the software renderer.
    const rim=view.renderer && !host.eco && data.parts.length<=24 &&
        data.parts.reduce((count,p)=>count+p.faces.length,0)<=75000;
    const attribute=data.positions?new Float32BufferAttribute(data.positions,3):null;
    for(const p of data.parts){
        requireValue(!byId.has(p.id)&&Array.isArray(p.travel)&&p.travel.every(Number.isFinite)&&p.travel.length===3);
        const positions=p.vertices?new Float32BufferAttribute(p.vertices,3):attribute;
        requireValue(positions && positions.count<=250000 && p.faces.length%3===0 && p.faces.length<=300000 &&
            p.faces.every(f=>Number.isInteger(f)&&f>=0&&f<positions.count));
        const indexed=new BufferGeometry();indexed.setAttribute('position',positions);indexed.setIndex(p.faces);
        const geo=toCreasedNormals(indexed,.57);
        indexed.dispose();
        geo.computeBoundingBox();
        const m=new Mesh(geo,new MeshStandardMaterial({side:DoubleSide,envMapIntensity:1.38,emissive:0xff9900,emissiveIntensity:0}));
        m.userData={...p,travel:new Vector3(...p.travel),centre:geo.boundingBox.getCenter(new Vector3())};
        if(rim){
            const line=new LineSegments(new EdgesGeometry(geo,38),
                new LineBasicMaterial({color:0xffffff,transparent:true,depthWrite:false,toneMapped:false}));
            m.add(line);
        }
        meshes.push(m);byId.set(p.id,m);scene.add(m);
    }
    const cover=meshes.some(m=>m.userData.cover);
    const drive=gearTrain(byId);
    let showingDrive=false,phase=0,displayPhase=0;
    const lock=()=>{manual=true;move=null};
    view.onManual=lock;
    const stage=$('viewport').dataset,slider=$('explode'),toggle=$('separate');
    const reference=data.reference===true;
    const singular=reference?'mesh group':'part';
    const plural=reference?'mesh groups':'parts';
    stage.reference=reference?'1':'0';
    const paths=$('paths'),pen=paths.getContext('2d');
    const right=new Vector3(),up=new Vector3(),eye=new Vector3(),centre=new Vector3();
    const delta=new Vector3(),corner=new Vector3(),pan=new Vector3();
    let glide=null,dragging=false,dragStamp=-1,zoomRatio=1;
    const request=()=>glide?.to??factor;
    // A display transform only. No source mesh, travel vector or export is edited.
    const spread=2.15;
    // Use the visible solids in camera space. A sphere enclosing an exploded
    // assembly leaves a great deal of vacant space on widescreen monitors.
    function frameDistance(){
        const theta=MathUtils.degToRad(at.yaw),phi=MathUtils.degToRad(at.pitch);
        eye.set(Math.sin(theta)*Math.cos(phi),Math.sin(phi),Math.cos(theta)*Math.cos(phi));
        right.set(Math.cos(theta),0,-Math.sin(theta));
        up.crossVectors(eye,right);
        const slope=Math.tan(MathUtils.degToRad(camera.fov*.5));
        const wide=slope*camera.aspect*.88,high=slope*(view.height<230?.68:.79);
        union.getCenter(centre);
        let left=-Infinity,rightmost=-Infinity,top=-Infinity,bottom=-Infinity;
        for(const m of meshes)if(m.visible){
            const {min,max}=m.geometry.boundingBox;
            delta.copy(m.position).sub(centre);
            for(let n=0;n<8;n++){
                corner.set(n&1?min.x:max.x,n&2?min.y:max.y,n&4?min.z:max.z).add(delta);
                const x=corner.dot(right),y=corner.dot(up),z=corner.dot(eye);
                rightmost=Math.max(rightmost,x+z*wide);left=Math.max(left,-x+z*wide);
                top=Math.max(top,y+z*high);bottom=Math.max(bottom,-y+z*high);
            }
        }
        if(left===-Infinity)return .6;
        // Balance the near and far ends in projection, not just in world
        // coordinates, so the closest end cap cannot crowd the edge.
        centre.addScaledVector(right,(rightmost-left)/2).addScaledVector(up,(top-bottom)/2);
        return Math.max(.25,(rightmost+left)/(2*wide),(top+bottom)/(2*high));
    }
    function project(){
        if(!manual){
            const distance=frameDistance()*zoomRatio/at.zoom;
            controls.maxDistance=Math.max(18,distance*1.4);
            view.look(at.yaw,at.pitch,distance,centre.add(pan));
        }
        view.redraw();
    }
    function keepAngle(){
        if(!manual)return;
        const v=delta.copy(camera.position).sub(controls.target);
        const distance=Math.max(.01,v.length());
        at={yaw:MathUtils.radToDeg(Math.atan2(v.x,v.z)),
            pitch:MathUtils.radToDeg(Math.asin(MathUtils.clamp(v.y/distance,-1,1))),zoom:1};
        zoomRatio=distance/frameDistance();
        pan.copy(controls.target).sub(centre);
        manual=false;
    }
    function updateDial(){
        // The thumb follows the pointer/keys. The model eases to the indicated stop.
        const percent=Math.round((glide?.direct?request():factor)*100),back=request()>=.995;
        slider.value=percent;
        slider.style.setProperty('--level',percent+'%');
        const label=percent+'%';
        if($('amount').value!==label)$('amount').value=label;
        const action=back?'Assemble':'Explode';
        if($('separate-label').textContent!==action)$('separate-label').textContent=action;
        toggle.classList.toggle('expanded',back);
        const state=glide?(glide.to>factor?'Separating':'Returning'):percent===0?'Assembled':back?'Exploded':'Separated';
        if($('pose').textContent!==state)$('pose').textContent=state;
    }
    function arrange(){
        union.makeEmpty();
        let travel=0;
        for(const m of meshes){
            const p=m.userData;
            const [begin,end]=p.interval??[0,1];
            const relative=unit((factor-begin)/(end-begin));
            m.position.copy(p.travel).multiplyScalar(spread*(p.interval?smooth(relative):relative));
            travel=Math.max(travel,m.position.length());
            if(m.visible)union.union(box.copy(m.geometry.boundingBox).translate(m.position));
        }
        shade.position.y=union.isEmpty()?-.5:union.min.y-.025;
        shade.scale.set(1.6+factor*spread,1.45+factor*spread,1);
        stage.offset=String(travel);
        stage.moving=String(!!glide);
        stage.progress=String(factor);
        updateDial();
        project();
    }
    function refresh(){
        for(const m of meshes){
            const p=m.userData;
            m.visible=!hidden.has(p.id)&&(!isolated||isolated===p.id);
            const chosen=p.id===selected;
            const mat=m.material;
            const [colour,metal,rough]=finishes[p.finish]||finishes.titanium;
            mat.color.setHex(colour);mat.metalness=metal;mat.roughness=rough;
            mat.emissiveIntensity=chosen?.38:0;
            const transparent=xray&&(p.cover||(!cover&&!chosen));
            if(transparent!==mat.transparent){
                mat.transparent=transparent;mat.depthWrite=!transparent;
                mat.opacity=transparent ? (drive ? .115 : .18) : 1;mat.needsUpdate=true;
            }
            if(rim){
                const edge=m.children[0].material;
                edge.color.setHex(chosen?0xffe199:transparent?0xaecee6:0xf1f3f4);
                edge.opacity=chosen?.74:transparent?.22:p.finish==='graphite'?.19:.07;
            }
            const key=keys.get(p.id);
            if(key){
                key.setAttribute('aria-current',String(chosen));
                const name=p.name+(hidden.has(p.id)?' · hidden':'');
                if(key.textContent!==name)key.textContent=name;
            }
        }
        press('xray',xray);
        stage.selected=selected;
        stage.shown=String(meshes.filter(m=>m.visible).length);
        stage.glass=String(meshes.filter(m=>m.visible && m.material.transparent).length);
        stage.accent=String(meshes.filter(m=>m.visible && m.material.emissiveIntensity>0).length);
        $('part-count').textContent=stage.shown+(hidden.size||isolated?' / '+meshes.length:'')+
            ' '+(meshes.length===1?singular:plural);
        arrange();
    }
    const original=new Map(meshes.map(m=>[m.userData.id,m.userData.finish]));
    const history=[];
    let scanning=false;
    function remember(){
        if(history.length===16)history.shift();
        history.push({selected,isolated,factor:request(),xray,hidden:[...hidden],finishes:meshes.map(m=>m.userData.finish)});
    }
    function undo(){
        if(history.length===0)return;
        const prev=history.pop();
        host.manual();move=null;manual=false;scanning=false;
        selected=prev.selected;isolated=prev.isolated;xray=prev.xray;
        hidden.clear();for(const id of prev.hidden)hidden.add(id);
        meshes.forEach((m,i)=>m.userData.finish=prev.finishes[i]);
        glide=null;
        refresh();setFactor(prev.factor,'undo');details();host.select(selected);
    }
    function targetVisible(show){
        if(!selected || !show && hidden.size>=meshes.length-1)return;
        host.manual();remember();isolated='';
        if(show)hidden.delete(selected);else hidden.add(selected);
        refresh();details();
    }
    function isolate(){
        if(!selected)return;
        host.manual();remember();isolated=isolated?'':selected;hidden.clear();manual=false;refresh();details();
    }
    function reveal(){
        host.manual();remember();hidden.clear();isolated='';manual=false;refresh();details();
    }
    function scan(){
        host.manual();move=null;scanning=true;host.inspect(true);
        const overlay=$('sweep');
        for(const old of overlay.getAnimations())old.cancel();
        if(!host.still)overlay.animate([{transform:'translateY(-80%)',opacity:0},
            {opacity:1,offset:.14},{opacity:1,offset:.76},{transform:'translateY(100%)',opacity:0}],
            {duration:1150,easing:easeCSS});
        $('title').textContent=reference?(selected?'Mesh inspection':'Reference model'):(selected?'Component inspection':'Assembly inspection');
        $('line').textContent=selected?byId.get(selected).userData.detail:
            reference?(meshes.length===1?'One continuous view. Rotate the model to inspect its shape.':meshes.length+' mesh groups. Select one to inspect its outline.'):
            meshes.length+' modelled parts. Select one to inspect its shape and role.';
        refresh();details();
    }
    function details(){
        const top=$('details'),part=byId.get(selected)?.userData;
        const dims=reference?'reference scale':data.extent.map(x=>Number(x.toFixed(2))).join(' × ')+' '+data.units;
        const children=[];
        if(host.assets.has('elevation')){
            const pic=node('img');pic.src=host.url('elevation');pic.alt='End elevation';children.push(pic);
        }
        children.push(node('strong',part?part.name:host.title),node('p',part?part.detail:meshes.length+' '+(meshes.length===1?singular:plural)+' · '+dims));
        if(part?.volume)children.push(node('p',Intl.NumberFormat('en-GB',{maximumFractionDigits:1}).format(part.volume)+' mm³ · model volume'));
        if(scanning){
            const panel=node('div','','readout');
            panel.append(node('small','GEOMETRY   /   LOCAL'));
            if(part){
                panel.append(node('p',Number(part.faces.length/3).toLocaleString('en-GB')+' triangles'));
                if(part.parent && byId.has(part.parent))
                    panel.append(node('p','Fits to '+byId.get(part.parent).userData.name));
            } else {
                panel.append(node('p',dims+' · assembled'));
                for(const [key,value] of Object.entries(data.design||{}))
                    panel.append(node('div',key.replace('FaceWidth','Face width')+'   '+value+(key==='Bolts'?'':' mm')));
            }
            panel.append(node('p','Model data only. No physical measurement.'));
            children.push(panel);
        }
        children.push(node('p',data.note));
        const actions=node('div','','row');
        if(part){
            const m=byId.get(selected);
            actions.append(choice(isolated?'Show all':'Isolate',isolate),
                choice(hidden.has(selected)?'Reveal':'Hide',()=>targetVisible(hidden.has(selected))));
            const select=node('select');select.setAttribute('aria-label','Preview finish');
            for(const value of Object.keys(finishes))select.add(new Option(value[0].toUpperCase()+value.slice(1),value));
            select.value=part.finish;select.onchange=()=>{
                host.manual();remember();m.userData.finish=select.value;refresh();details();
            };
            actions.append(select);
            if(original.get(part.id)!==part.finish)children.push(node('p','Preview only · exported model unchanged.'));
        }
        actions.append(choice('Reveal all',reveal));
        if(history.length)actions.append(choice('Undo view',undo));
        children.push(actions);
        if(data.design && meshes.length>1)
            children.push(node('p','Say “Show the CAD files” or “Save the animation”.','tip'));
        top.replaceChildren(...children);
    }
    function choose(id,open=true){
        host.manual();move=null;
        selected=byId.has(id)?id:'';
        if(isolated && selected)isolated=selected;
        if(open)host.inspect(true);
        if(selected && scanning){
            $('line').textContent=byId.get(selected).userData.detail;
            $('title').textContent='Component inspection';
        }
        refresh();details();
        host.select(selected);
    }
    for(const m of meshes){
        const p=m.userData,key=choice(p.name,()=>choose(p.id));
        keys.set(p.id,key);$('items').append(key);
    }
    view.pick=ray=>{
        const hits=ray.intersectObjects(meshes.filter(m=>m.visible),false);
        const hit=hits.find(h=>!h.object.material.transparent)||hits[0];
        choose(hit?.object.userData.id||'',!!hit);
    };
    view.overlay=()=>{
        if(pen && !paths.hidden){
            const w=paths.width/2,h=paths.height/2;
            pen.clearRect(0,0,w*2,h*2);
            // Anchor each leader to its actual assembled centre. Draw behind
            // solids so the traces never obscure a selection or surface detail.
            if(factor>.015 && !isolated && !host.eco && meshes.length<=32){
                pen.setLineDash([4,5]);
                pen.lineWidth=Math.max(1,w/view.width*2);
                const from=delta,to=corner;
                for(const part of meshes){
                    if(!part.visible||part.position.lengthSq()<.00001)continue;
                    from.copy(part.userData.centre).project(camera);
                    to.copy(part.userData.centre).add(part.position).project(camera);
                    if(Math.max(Math.abs(from.z),Math.abs(to.z))>1)continue;
                    const focus=selected===part.userData.id;
                    pen.strokeStyle=focus?'#ffe0a7':'#e5ad5d';
                    pen.globalAlpha=Math.min(1,factor*6)*(focus?.95:selected?.12:.42);
                    pen.beginPath();
                    pen.moveTo((1+from.x)*w,(1-from.y)*h);
                    pen.lineTo((1+to.x)*w,(1-to.y)*h);
                    pen.stroke();
                }
            }
        }
        const m=byId.get(selected);
        view.label(m?.visible?m.userData.name:'',m?m.userData.centre.clone().add(m.position):null);
    };
    view.software=(ctx)=>paintMesh(ctx,view,meshes);
    function setFactor(n,method='command'){
        if(!Number.isFinite(n)||meshes.length<2)return;
        host.manual();move=null;showingDrive=false;
        keepAngle();
        const to=unit(n),distance=Math.abs(to-factor);
        const quick=method==='drag'||method==='key'||method==='undo';
        const ms=quick?(method==='drag'?78:175):180+490*Math.sqrt(distance);
        glide=distance<.0001||host.still?null:{from:factor,to,start:performance.now(),ms,
            drag:method==='drag',direct:method==='key'||method==='drag'||method==='pointer'};
        if(!glide)factor=to;
        arrange();
        $('title').textContent=to===0?'Assembled':to===1?'Exploded view':'Manual separation';
        $('line').textContent=to===0?'All '+plural+' return to their original positions.':
            'Select a '+singular+' to inspect it.'+(history.length?' Press U to undo the last change.':'');
    }
    $('scan').hidden=false;
    $('scan').onclick=scan;
    $('manual').hidden=meshes.length<2;
    $('xray').hidden=meshes.length<2;
    $('xray').onclick=()=>{host.manual();remember();xray=!xray;refresh();details()};
    toggle.onclick=()=>{remember();setFactor(request()>=.995?0:1);details()};
    slider.onpointerdown=()=>{remember();dragging=true;dragStamp=-1};
    slider.onpointerup=slider.onpointercancel=slider.onlostpointercapture=()=>{dragging=false};
    slider.onkeydown=e=>{
        if(!e.repeat && /^(Arrow(Left|Right|Up|Down)|Page(Up|Down)|Home|End)$/.test(e.key))remember();
    };
    slider.onchange=()=>details();
    slider.oninput=e=>{
        const held=dragging && dragStamp!==-1;
        dragStamp=performance.now();
        setFactor(e.target.valueAsNumber/100,held?'drag':dragging?'pointer':'key');
    };
    paths.hidden=!pen;
    $('model-info').hidden=false;
    const sizes=data.extent.map(x=>Number(x.toFixed(2)));
    const dimensions=sizes.join(' × ')+' '+data.units;
    const legend=$('legend');
    let legendText='';
    function updateDrive(){
        const active=drive && showingDrive && !host.still && xray && factor===0;
        const label=active?'Ideal reduction   /   '+drive.reduction+' : 1':dimensions;
        if(label!==legendText){
            legendText=label;
            if(active || host.still || host.eco)legend.textContent=label;
            else {
                legend.replaceChildren();
                // Reserve the final width from frame one. Animate the actual
                // extents only, never the value or the model's scale.
                sizes.forEach((value,i)=>{
                    if(i)legend.append(' × ');
                    legend.append(node('span',String(value),'axis-size'));
                });
                legend.append(' '+data.units);
            }
        }
        return drive?.turn(active?displayPhase:0)??false;
    }
    view.onSize=()=>{
        const scale=Math.min(host.eco?1:1.5,devicePixelRatio,Math.sqrt(1800000/(view.width*view.height)));
        const w=Math.round(view.width*scale),h=Math.round(view.height*scale);
        if(paths.width!==w||paths.height!==h){paths.width=w;paths.height=h}
        updateDrive();project();
    };
    view.onSize();
    view.animating=()=>!!glide||host.playing&&(!!move||displayPhase!==phase);
    view.animate=(dt,now)=>{
        // Smooth the clock's discrete samples without adding a second clock.
        if(displayPhase!==phase){
            displayPhase+=Math.min(1,dt*15)*(phase-displayPhase);
            if(Math.abs(phase-displayPhase)<.0002)displayPhase=phase;
        }
        const changed=updateDrive();
        if(glide){
            const t=host.still?1:unit((now-glide.start)/glide.ms);
            const u=glide.drag?ease(t):pace(t);
            if(t===1){factor=glide.to;glide=null}
            else factor=MathUtils.lerp(glide.from,glide.to,u);
            arrange();return true;
        }
        if(!move||!host.playing)return changed;
        move.t=host.still?1:unit(move.t+dt/move.duration);
        const t=smooth(move.t);
        for(const k of ['yaw','pitch','zoom'])at[k]=MathUtils.lerp(move.prev[k],move.target[k],t);
        if(move.turn && move.t<1)at.yaw+=360*t;
        factor=MathUtils.lerp(move.from,move.end,pace(move.t));
        if(move.t===1)move=null;
        arrange();return true;
    };
    function reset(){
        for(const m of meshes)m.userData.finish=original.get(m.userData.id);
        history.length=0;scanning=false;selected=isolated='';hidden.clear();xray=false;manual=false;
        host.select('');
        showingDrive=false;phase=displayPhase=0;
        factor=0;move=null;glide=null;at={yaw:data.flatKeys?17:data.noseFirst?-41:41,pitch:data.flatKeys?35:16,zoom:1};
        pan.set(0,0,0);zoomRatio=1;
        $('title').textContent='Assembled';
        $('line').textContent='Select a part to inspect it. Drag the model to orbit.';
        refresh();details();
    }
    reset();
    return {
        view,reset,choose,
        transport(playing,ended){
            if(ended && glide){glide=null;arrange()}
        },
        motion(still){
            if(still){
                for(const anim of $('sweep').getAnimations())anim.cancel();
                if(glide){factor=glide.to;glide=null;arrange()}
                if(move && host.playing){at=move.target;factor=move.end;move=null;arrange()}
            }
        },
        progress(value){
            if(!showingDrive)return;
            phase=value;
            if(!host.playing || host.still)displayPhase=value;
            if(!host.still)view.redraw();
        },
        shot(events){
            glide=null;pan.set(0,0,0);zoomRatio=1;
            const card=events.display_cards,{yaw,pitch,zoom}=events.camera_move;
            const target={yaw,pitch,zoom},end=events.animate_explode??0;
            selected=events.highlight??'';xray=events.xray??false;
            showingDrive=!!drive && xray && end===0;
            phase=displayPhase=showingDrive?unit(card.position):0;
            scanning=false;isolated='';hidden.clear();host.select(selected);
            if(host.still||!card.motion||manual){move=null;at=target;factor=end}
            else {
                // Orbit once on the assembled opening shot and land exactly
                // on its authored angle. Scrubbing and manual orbit take over.
                const turn=card.index===0 && !card.position && !host.eco && end===0 && !xray;
                const duration=turn?Math.min(5.2,card.seconds*.93):Math.min(2.7,card.seconds*.55);
                const prev={...at,yaw:at.yaw+360*Math.round((target.yaw-at.yaw)/360)};
                move={prev,target,t:0,duration,from:factor,end,turn};
            }
            manual=false;refresh();details();
        },
        control(action,n){
            if(action==='separate'&&meshes.length>1){remember();setFactor(n);details()}
            if(action==='isolate'&&!isolated)isolate();
            if(action==='hide')targetVisible(false);
            if(action==='reveal')targetVisible(true);
            if(action==='all')reveal();
            if(action==='scan')scan();
            if(action==='preview-undo')undo();
            if(action==='select')choose(n);
        },
        key(e){
            if(e.key==='+'||e.key==='='||e.key==='-'){
                if(meshes.length<2)return false;
                const next=unit(Math.round(request()*100+(e.key==='-'?-10:10))/100);
                if(!e.repeat && next!==request())remember();
                setFactor(next,'key');
            }
            else if(e.key.toLowerCase()==='e'&&!$('manual').hidden){if(!e.repeat)toggle.click()}
            else if(e.key.toLowerCase()==='s')scan();
            else if(e.key.toLowerCase()==='u')undo();
            else if(e.key.toLowerCase()==='x'&&!$('xray').hidden)$('xray').click();
            else return false;
            return true;
        },
        dispose(){
            $('scan').onclick=slider.onpointerdown=slider.oninput=slider.onchange=$('xray').onclick=toggle.onclick=null;
            slider.onpointerup=slider.onpointercancel=slider.onlostpointercapture=slider.onkeydown=null;
            paths.hidden=$('model-info').hidden=true;
            paths.width=paths.height=1;
            for(const anim of $('sweep').getAnimations())anim.cancel();
            view.dispose();
        }
    };
}
