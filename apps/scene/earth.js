import { $,node,press,choice,unit,smooth,makeView,requireValue } from './view.js';
import {xyz,coords,earthSurface,relief} from './earth-surface.js';
import {trace} from './flight.js';

const bearing=(from,to)=>((to-from+540)%360)-180;
const hemisphere=(x,a,b)=>Math.abs(x).toFixed(2)+'° '+(x<0?a:b);
const coordinate=m=>hemisphere(m.lat,'S','N')+'   '+hemisphere(m.lon,'W','E');
function formatter(zone){
    if(!zone)return null;
    try{return new Intl.DateTimeFormat('en-GB',{timeZone:zone,hour:'2-digit',minute:'2-digit',weekday:'short'})}
    catch{return null}
}
function starField(root){
    const space=node('canvas','','star-field');
    root.prepend(space);
    space.width=1700;space.height=880;
    const b=space.getContext('2d');
    // Seeded positions hold steady through a resize or change of place.
    let s=49;
    const rand=()=>((s=(s*16807)%2147483647)/2147483647);
    for(let i=0;i<980;i++){
        const x=rand()*space.width,y=rand()*space.height;
        b.fillStyle='rgba(196,221,250,'+(.13+.58*rand())+')';
        b.beginPath();b.arc(x,y,.26+rand()**4*1.23,0,Math.PI*2);b.fill();
    }
}

export async function earth(host,data){
    const marks=data.marks;
    requireValue(Array.isArray(marks)&&marks.length<=12&&marks.every((m,i)=>
        m.id==='pin'+i&&Number.isFinite(m.lat)&&Number.isFinite(m.lon)&&Math.abs(m.lon)<=180&&Math.abs(m.lat)<=90));
    const atlas=await relief(host,data);
    requireValue(!host.abort.signal.aborted);
    const view=makeView(host,{fov:34,pan:false,software:host.eco});
    const surface=earthSurface(view,atlas,host);
    const {root,camera,controls}=view;
    root.dataset.layout='atlas';
    root.setAttribute('aria-label','Earth. Drag to orbit, scroll or press plus and minus to zoom. D switches daylight shading.');
    if(!host.eco)starField(root);
    controls.minDistance=1.14;controls.maxDistance=10;
    const moving=['route','flight'].includes(data.mode);
    const paired=moving||data.mode==='compare';
    const flight=moving?trace(view,...marks):null;
    const tools=node('div','','atlas-tools');
    const day=choice('Day / night',()=>light(!lit));
    day.id='day';day.title='Solar shading using the PC clock (D)';
    const closer=choice('+',()=>zoom(.78)),further=choice('−',()=>zoom(1.28));
    closer.setAttribute('aria-label','Zoom in');further.setAttribute('aria-label','Zoom out');
    tools.append(day,further,closer);$('tools').prepend(tools);
    $('inspect-title').textContent='Atlas';$('parts').textContent='Places';
    const badge=node('div','','atlas-badge');
    const over=node('small'),heading=node('strong'),when=node('span'),weather=node('p');
    weather.id='conditions';weather.hidden=true;
    badge.append(over,heading,when,weather);
    root.append(badge);
    const tag=node('div','','atlas-note');
    if(paired){
        tag.append(node('small',moving?(data.live?'Illustrative · no live feed':'Illustrative path'):'Great circle'),
            node('strong',marks[1].distance));
    }else tag.append(node('small','Natural Earth'),node('span','Offline atlas'));
    root.append(tag);
    // Native type-ahead works with the keyboard, pen and touch. Only the
    // country code goes back to the atlas, never an arbitrary command.
    const countries=node('select','','atlas-countries');
    countries.setAttribute('aria-label','Find a country or territory');
    const prompt=node('option','Find a country…');
    prompt.value='';prompt.disabled=true;
    countries.append(prompt);
    for(const [code,name] of data.countries||[]){
        const option=node('option',name);
        option.value=code;
        countries.append(option);
    }
    countries.value=marks[0]?.kind==='C'?marks[0].cc.toUpperCase():'';
    countries.onchange=()=>{
        if(!/^[A-Z]{2}$/.test(countries.value))return;
        host.manual();
        host.send('country',countries.value);
    };
    // Orbit controls are bound to the parent viewport on the canvas renderer.
    for(const event of ['pointerdown','wheel'])countries.addEventListener(event,e=>e.stopPropagation());
    tag.append(countries);
    const timetable=node('div','','atlas-times');
    if(paired)root.append(timetable);
    const pins=marks.map((m,i)=>{
        const pin=choice('',()=>visit(i));pin.id=m.id;pin.className='atlas-pin';
        pin.title=m.name;pin.setAttribute('aria-label',m.name);
        const label=node('span',m.label);pin.append(label);
        const item=choice('',()=>visit(i));
        item.append(node('strong',m.label),node('span',i===0?m.region:m.distance+' · '+m.country));
        item.className='city-entry';
        $('items').append(item);root.append(pin);
        const row=choice('',()=>visit(i)),clock=node('time');
        if(paired){
            if (moving) row.append(node('small',i===0?'Origin':'Destination'));
            row.append(node('span',m.label),clock);
            timetable.append(row);
        }
        return {m,pin,item,label,row,clock,format:formatter(m.zone),p:xyz(m.lon,m.lat)};
    });
    const zoneLabel=node('p','','readout');
    const help=node('p','Pick a country or say “Take me to Rome”. Drag to orbit, scroll to zoom. D toggles daylight.','tip');
    let selected=-1,lit=false,conditions='',flightRatio=0;
    const home=()=>Math.min(8.4,3.92/Math.min(1,camera.aspect));
    const desired=(m,zoom=1)=>[m?.lon??16,m?.lat??19,home()/zoom];
    const start=host.previous||[(marks[0]?.lon??44)-73,13,home()*1.1];
    let travel=null,follow=false,pausedByHand=false,chapterTime=0,reported=0;
    const pose=()=>[...coords(camera.position),camera.position.length()];
    function set([lon,lat,d]){
        view.fixed=true;
        controls.enableDamping=false;
        view.look(lon,Math.max(-89.8,Math.min(89.8,lat)),Math.max(controls.minDistance,Math.min(controls.maxDistance,d)));
    }
    function move(end,seconds=1.1,automatic=false){
        follow=false;
        if(host.still||!seconds){travel=null;set(end);return}
        travel={start:pose(),end,time:0,seconds,automatic};view.redraw();
    }
    function zoom(factor){
        host.manual();manual();
        const end=pose();end[2]*=factor;
        move(end,.36);
    }
    function light(value){
        lit=value;press('day',value);
        root.dataset.day=String(lit);
        surface.day(lit);
        clocks();
    }
    function clocks(){
        const now=new Date(),utc=now.toISOString().slice(11,16)+' UTC';
        for(const p of pins)p.clock.textContent=p.format?p.format.format(now):'';
        const p=pins[selected];
        if(p){
            const time=p.clock.textContent;
            when.textContent=(time?time+'   ·   ':'')+coordinate(p.m);
            zoneLabel.textContent=[coordinate(p.m),time,p.m.zone?.replaceAll('_',' ')].filter(Boolean).join('  ·  ');
        }else when.textContent=utc;
        $('legend').textContent=lit?'Daylight   ·   '+utc:'';
    }
    function info(i){
        if(selected===i && heading.textContent){host.select(pins[i]?.m.id||'');return}
        selected=i;
        const p=pins[i],m=p?.m;
        root.dataset.mark=m?.id||'';
        host.select(m?.id||'');
        for(const [j,k] of pins.entries()){
            k.item.setAttribute('aria-current',String(i===j));
            k.pin.setAttribute('aria-current',String(i===j));
            k.row.setAttribute('aria-current',String(i===j));
        }
        over.textContent=m?(m.kind==='C'?'Country':m.country):'Earth';
        heading.textContent=m?.label||'World view';
        heading.title=heading.textContent;
        weather.hidden=!conditions||i!==0;
        if(m){
            const source=choice(m.kind==='A'?'OurAirports ↗':'GeoNames ↗',()=>host.send('cite',m.id));
            const role=m.kind==='C'||m.kind==='R'?m.detail:m.kind==='K'?'Capital of '+m.country:m.kind==='A'?'Airport · '+m.country:m.region;
            $('details').replaceChildren(node('strong',m.name),node('p',role),zoneLabel,source,help);
        }else $('details').replaceChildren(node('strong','Planet Earth'),help,node('p','Offline terrain and country outlines by Natural Earth. Name a city or an airport to start a journey.'));
        clocks();view.redraw();
    }
    function visit(i){
        if(!pins[i])return;
        host.manual();manual();info(i);
        if(innerWidth<781)host.inspect(false);
        move(desired(pins[i].m,pins[i].m.kind==='C'?1.43:2.5));
    }
    function manual(){
        travel=null;follow=false;view.fixed=false;pausedByHand=true;
    }
    function reset(){
        manual();info(pins.length?0:-1);flightRatio=0;light(false);
        move(desired(marks[0]));
    }
    set(start);info(pins.length?0:-1);light(false);
    // Change every visible time together, just after the minute turns. Never
    // leave a paused, hidden or background atlas running an interval.
    let tick;
    function syncTime(){
        clearTimeout(tick);
        if(document.hidden)return;
        clocks();
        if(lit)surface.day(true);
        tick=setTimeout(syncTime,60040-Date.now()%60000);
    }
    document.addEventListener('visibilitychange',syncTime);
    syncTime();
    view.onManual=manual;
    view.animating=()=>!!(travel && (!travel.automatic||host.playing)) || !!(follow && host.playing && !host.still && flightRatio<1);
    function advance(t){
        flightRatio=unit(t);
        const [x,y]=flight.at(flightRatio);
        const z=1.25+.35*(1-smooth(unit(flightRatio*4)))-.32*Math.sin(flightRatio*Math.PI);
        set([x,y,home()/z]);
    }
    view.animate=dt=>{
        if(travel && (!travel.automatic || host.playing || host.still)){
            travel.time+=dt;
            const u=host.still?1:smooth(unit(travel.time/travel.seconds));
            const [x,y,z]=travel.start,[lon,lat,d]=travel.end;
            set([x+bearing(x,lon)*u,y+(lat-y)*u,z+(d-z)*u+Math.sin(u*Math.PI)*Math.abs(bearing(x,lon))/200]);
            if(u===1)travel=null;
            return true;
        }
        if(follow && host.playing && !host.still && flightRatio<1){
            advance(Math.min(reported+.18/chapterTime,flightRatio+dt/chapterTime));
            return true;
        }
        return false;
    };
    const screenPoint=camera.position.clone();
    view.overlay=()=>{
        const [x,y,z]=pose();
        root.dataset.lon=x.toFixed(4);root.dataset.lat=y.toFixed(4);root.dataset.distance=z.toFixed(3);
        controls.rotateSpeed=Math.min(1,(z-1)*.5);
        flight?.draw(flightRatio);
        const drawn=[];
        const ordered=[...pins].sort((a,b)=>Number(b===pins[selected])-Number(a===pins[selected]));
        for(const {p,pin,label} of ordered){
            const at=screenPoint.copy(p).project(camera);
            const x=(at.x+1)*view.width/2,y=(1-at.y)*view.height/2;
            const active=pin===pins[selected]?.pin;
            const hidden=p.dot(camera.position)<=1.001 || x<9||x>view.width-9||y<10||y>view.height-10||
                drawn.some(([a,b])=>Math.hypot(x-a,y-b)<20);
            if(hidden!==pin.hidden)pin.hidden=hidden;
            if(hidden)continue;
            drawn.push([x,y]);
            pin.style.left=(x-11)+'px';pin.style.top=(y-11)+'px';
            label.classList.toggle('west',x>view.width*.65);
            label.hidden=!(active||paired||pin.matches(':hover')||pin===document.activeElement);
        }
    };
    return {
        view,pose,reset,
        shot(e){
            const shot=e.display_cards,c=e.camera_move;
            const id=marks.findIndex(m=>m.id===e.highlight);
            pausedByHand=false;follow=false;travel=null;
            info(id>=0?id:shot.index===2&&flight?0:-1);
            if(flight && shot.title==='Great-circle path'){
                follow=true;chapterTime=shot.seconds;reported=shot.position;
                if(host.still && shot.motion){flightRatio=1;set([...flight.at(.5),home()*1.08])}
                else advance(shot.position);
            }else{
                flightRatio=shot.index>1?1:0;
                const end=[c.yaw,c.pitch,home()/c.zoom];
                move(end,shot.motion?Math.min(3.8,shot.seconds*.6):0,true);
            }
        },
        progress(t){
            if(!follow||pausedByHand||host.still)return;
            reported=t;
            if(!host.playing||Math.abs(flightRatio-t)>.1||t>=1)advance(t);
            view.redraw();
        },
        control(command,value){
            if(command==='pin')visit(marks.findIndex(m=>m.id===value));
            if(command==='day')light(Boolean(value));
            if(command==='closer'||command==='further')zoom(command==='closer'?.78:1.28);
            if(command==='fit'){manual();move([...pose().slice(0,2),home()])}
            if(command==='weather'){
                conditions=String(value).slice(0,250);weather.textContent=conditions;weather.hidden=selected!==0;
            }
        },
        key(e){
            if(e.key==='+'||e.key==='=')zoom(.78);
            else if(e.key==='-')zoom(1.28);
            else if(e.key.toLowerCase()==='d')light(!lit);
            else return false;
            return true;
        },
        dispose(){
            clearTimeout(tick);document.removeEventListener('visibilitychange',syncTime);
            tools.remove();surface.release();view.dispose();
        }
    };
}
