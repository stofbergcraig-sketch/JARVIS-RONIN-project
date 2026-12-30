import {stratify,tree} from 'd3-hierarchy';
import {$, node, choice, requireValue} from './view.js';

function svg(kind,attrs={},text=''){
    const e=document.createElementNS('http://www.w3.org/2000/svg',kind);
    for(const [k,v] of Object.entries(attrs))e.setAttribute(k,v);
    if(text)e.textContent=text;
    return e;
}

export function diagram(host,data){
    const {nodes,source}=data;
    requireValue(nodes.length>1 && nodes.length<=32 && nodes.every(n=>host.steps.includes(n.label)));
    const root=stratify().id(d=>d.key).parentId(d=>d.parent)(nodes);
    requireValue(root.id==='centre' && root.height<=2);
    // Fixed angular slots. Folding a branch doesn't move the other nodes.
    tree().size([2*Math.PI,1]).separation(()=>1)(root);
    const panel=$('viewport'),network=svg('svg',{class:'network',role:'group','aria-label':'Concept map'});
    panel.dataset.backend='SVG';
    panel.setAttribute('aria-label','Pan the map by dragging. Scroll to zoom. Select a point with Enter. Use the List button for a text version.');
    const box=node('div','','diagram'),flat=node('div','','flat-concepts');
    panel.replaceChildren(box);box.append(network,flat);
    const centre=svg('g'),base=svg('g'),lines=svg('g'),points=svg('g');
    network.append(centre);centre.append(base,lines,points);
    const titles=new Map(),edges=new Map(),options=new Map(),linear=new Map();
    const all=root.descendants(),child=all.filter(d=>d.depth===2);
    let mode=host.still?'list':'auto',expanded=true,focus=root.id,drag,clickBlocked=false;
    let width=0,height=0,scale=1,shift=[0,0],zoom=1;
    const tools=node('div','','concept-tools row');
    const layout=choice('List',()=>setMode(flat.hidden?'list':'map'));
    const fold=choice('Collapse',()=>{host.manual();toggle(!expanded)});
    const link=choice('Source',()=>host.send('cite',focus));
    link.title=source+' · '+data.host;
    fold.hidden=child.length===0;
    tools.append(layout,fold,link);
    $('tools').prepend(tools);
    $('inspect-title').textContent='Connections';
    $('parts').textContent='Index';
    const related=d=>d.ancestors().map(o=>o.data.label).reverse().join('  ›  ');
    function choose(d){
        if(!expanded&&d.depth===2)toggle(true);
        host.manual();host.send('chapter',d.id);
    }
    for(const d of all){
        const info=d.data;
        const g=svg('g',{'data-key':d.id,role:'button',tabindex:'0',
            'aria-label':related(d)+'. '+info.edge,class:'pin depth'+d.depth});
        g.append(svg('title',{},info.note));
        const r=d.depth===0?65:d.depth===1?37:24;
        g.append(svg('circle',{r:r+8,class:'aura'}),svg('circle',{r,class:'dial'}));
        if(!d.depth){
            for(let a=0;a<360;a+=6)g.append(svg('path',{d:'M0 -'+(a%30===0?65:70)+' V-75',transform:'rotate('+a+')',class:'notch'}));
            g.append(svg('circle',{r:81,class:'orbit'}));
        }else{
            const wire=svg('path',{'data-target':d.id});
            lines.append(wire);edges.set(d.id,wire);
        }
        const group=svg('g',{class:'pin-tag'});
        const w=Math.max(100,info.label.length*8.2+24,info.edge.length*6.3+14);
        group.append(svg('rect',{x:-w/2,y:-21,width:w,height:43,rx:9}),
            svg('text',{y:-1},info.label),svg('text',{y:14,class:'edge'},info.edge));
        g.append(group);
        g.addEventListener('click',()=>{if(!clickBlocked)choose(d)});
        g.addEventListener('keydown',e=>{
            if(e.key==='Enter'||e.key===' '){e.preventDefault();e.stopPropagation();choose(d)}
        });
        const item=choice(info.label,()=>{choose(d);if(window.innerWidth<781)host.inspect(false)});
        const simple=choice('',()=>choose(d));
        simple.append(node('span',info.label),node('small',info.edge),node('p',info.note));
        if(d.depth>1)simple.firstChild.textContent=d.parent.data.label+'  /  '+info.label;
        linear.set(d.id,simple);flat.append(simple);
        $('items').append(item);options.set(d.id,item);
        points.append(g);titles.set(d.id,g);
    }
    function select(id){
        const current=all.find(d=>d.id===id)||root;
        focus=current.id;
        if(current.depth===2&&!expanded)toggle(true);
        const path=current.ancestors();
        for(const d of all){
            const active=d===current;
            const el=titles.get(d.id);
            el.classList.toggle('chosen',active);
            el.classList.toggle('parent',!active&&path.includes(d));
            edges.get(d.id)?.classList.toggle('route',path.includes(d));
            for(const e of [el,options.get(d.id),linear.get(d.id)])e.setAttribute('aria-current',String(active));
        }
        const detail=$('details');
        detail.replaceChildren(node('strong',current.data.label),node('p',current.data.note),
            node('p',related(current),'tip'),choice('Review source',()=>host.send('cite',focus)));
        detail.lastChild.title=source;
        panel.dataset.selected=focus;
        host.select(focus);
        if(!flat.hidden){
            let b=linear.get(focus),top=b.offsetTop;
            if(top<flat.scrollTop || top+b.offsetHeight>flat.scrollTop+flat.clientHeight)
                flat.scrollTo({top:Math.max(0,top-10),behavior:host.still?'instant':'smooth'});
        }
    }
    function transform(){
        const limit=1.1*zoom;
        shift[0]=Math.max(-width*limit,Math.min(width*limit,shift[0]));
        shift[1]=Math.max(-height*limit,Math.min(height*limit,shift[1]));
        centre.setAttribute('transform','translate('+(width/2+shift[0])+' '+(height/2+shift[1])+') scale('+(zoom*scale)+')');
    }
    function size(){
        width=network.clientWidth || box.clientWidth;height=network.clientHeight || box.clientHeight;
        const list=mode==='list'||(mode==='auto'&&(width<625 || height<270 || host.still));
        flat.hidden=!list;network.hidden=list;
        network.style.display=list?'none':'';
        layout.textContent=list?'Map':'List';
        fold.hidden=list||child.length===0;
        if(list)return;
        const nested=child.length&&expanded;
        // Spread slots around an ellipse sized for the actual viewport.
        let hx=nested?462:390, hy=nested?218:202;
        scale=Math.max(.38,Math.min(1.45,width/(hx*2),height/(hy*2)));
        hx=Math.max(hx,Math.min(1.4*hx,width/scale/2));
        hy=Math.max(hy,Math.min(1.24*hy,height/scale/2));
        base.replaceChildren();
        let rx=hx-91,ry=hy-43;
        for(const radius of (nested?[.67,1]:[1])){
            const guide=svg('ellipse',{rx:rx*radius,ry:ry*radius,class:'contour'});
            base.append(guide);
        }
        network.classList.toggle('nested',!!nested);
        const byId=new Map();
        const rotate=all.filter(d=>d.depth===1).length===4?0:nested?Math.PI/15:Math.PI/12;
        for(const d of all){
            const r=d.depth===0?0:d.depth===2||!nested?1:.635;
            const rad=d.x+rotate;
            const x=rx*Math.sin(rad)*r, y=-ry*Math.cos(rad)*r;
            const g=titles.get(d.id),wire=edges.get(d.id);
            const show=expanded||d.depth!==2;
            g.setAttribute('transform','translate('+x+' '+y+')');
            g.style.display=show?'':'none';
            byId.set(d.id,[x,y]);
            if(wire){
                const [a,b]=byId.get(d.parent.id);
                const v=(x-a)*.12,w=(y-b)*.12;
                wire.setAttribute('d','M '+a+' '+b+' Q '+((a+x)/2+w)+' '+((y+b)/2-v)+' '+x+' '+y);
                wire.style.display=show?'':'none';
            }
        }
        transform();
    }
    function setMode(value){host.manual();mode=value;size();select(focus)}
    function toggle(on){
        expanded=on;fold.textContent=on?'Collapse':'Expand';
        fold.setAttribute('aria-expanded',String(on));
        size();
        const d=child.find(d=>d.id===focus);
        if(!on&&d)choose(d.parent);
    }
    function zoomTo(factor,x=0,y=0){
        const old=zoom;
        zoom=Math.min(4.5,Math.max(.58,factor));
        shift=[x+(shift[0]-x)*zoom/old,y+(shift[1]-y)*zoom/old];
        transform();
    }
    network.onwheel=e=>{
        e.preventDefault();host.manual();
        const rect=network.getBoundingClientRect();
        zoomTo(zoom*Math.exp(-Math.sign(e.deltaY)*.12),e.clientX-rect.left-width/2,e.clientY-rect.top-height/2);
    };
    network.onpointerdown=e=>{
        clickBlocked=false;
        if(e.button!==0)return;
        drag={x:e.clientX,y:e.clientY,s:shift.slice(),id:e.pointerId};
    };
    network.onpointermove=e=>{
        if(!drag||e.pointerId!==drag.id||!e.buttons)return;
        const x=e.clientX-drag.x,y=e.clientY-drag.y;
        if(!clickBlocked&&x*x+y*y<25)return;
        if(!clickBlocked){host.manual();network.setPointerCapture(e.pointerId)}
        clickBlocked=true;
        shift=[drag.s[0]+x,drag.s[1]+y];transform();
    };
    network.onpointerup=network.onpointercancel=()=>drag=null;
    const observer=new ResizeObserver(size);observer.observe(box);
    size();select(root.id);
    const reset=()=>{zoom=1;shift=[0,0];mode='auto';toggle(true);choose(root);size()};
    return {
        view:{redraw(){},size},reset,
        shot:e=>{select(e.highlight);host.painted(performance.now())},
        control(cmd,key){
            if(cmd==='expand'||cmd==='collapse'){mode='map';toggle(cmd==='expand')}
            if(cmd==='map'||cmd==='list')setMode(cmd);
            if(cmd==='focus'&&titles.has(key)){
                setMode('map');
                const m=titles.get(key).transform.baseVal.consolidate().matrix;
                zoom=1.6;shift=[-m.e*scale*zoom,-m.f*scale*zoom];transform();
            }
        },
        key(e){
            if(e.key==='+'||e.key==='='||e.key==='-'){host.manual();zoomTo(zoom*(e.key==='-'?.8:1.25));return true}
            if(e.key==='ArrowLeft'||e.key==='ArrowRight'){
                const i=(all.findIndex(d=>d.id===focus)+(e.key==='ArrowLeft'?-1:1)+all.length)%all.length;
                choose(all[i]);return true;
            }
        },
        dispose(){observer.disconnect();tools.remove();panel.removeAttribute('aria-label')}
    };
}
