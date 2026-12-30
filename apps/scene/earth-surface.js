import {CanvasTexture,Mesh,ShaderMaterial,BackSide,AdditiveBlending,SphereGeometry,
    Vector3,RepeatWrapping} from 'three';
import {node,requireValue,unit} from './view.js';

const rad=Math.PI/180;
export function xyz(lon,lat,r=1){
    const y=lat*rad,x=lon*rad;
    return new Vector3(Math.sin(x)*Math.cos(y),Math.sin(y),Math.cos(x)*Math.cos(y)).multiplyScalar(r);
}
export const coords=p=>[Math.atan2(p.x,p.z)/rad,Math.asin(Math.max(-1,Math.min(1,p.y/p.length())))/rad];

// NOAA GML fractional-year approximation. Longitude is positive east.
// This is a day/night aid, never used for observation or navigation.
export function sunlight(now){
    const year=now.getUTCFullYear(),start=Date.UTC(year,0,1),days=(Date.UTC(year+1,0,1)-start)/86400000;
    const gamma=2*Math.PI*((now-start)/86400000-.5)/days;
    const c=n=>Math.cos(gamma*n),s=n=>Math.sin(gamma*n);
    const eq=229.18*(.000075+.001868*c(1)-.032077*s(1)-.014615*c(2)-.040849*s(2));
    const dec=.006918-.399912*c(1)+.070257*s(1)-.006758*c(2)+.000907*s(2)-.002697*c(3)+.00148*s(3);
    return xyz(180-((now.getUTCHours()*60+now.getUTCMinutes())+eq)/4,dec/rad);
}

function raster(width,height){
    const b=node('canvas');b.width=width;b.height=height;return b;
}
export async function relief(host,data){
    requireValue(data.outlines.length<=2);
    const img=node('img'),small=host.eco;
    img.src=host.url(small?'small':'relief');
    const borders=await Promise.all(data.outlines.map(async code=>{
        requireValue(/^[a-z]{2}$/.test(code));
        const response=await fetch(host.url('region-'+code),{signal:host.abort.signal,credentials:'omit',redirect:'error'});
        requireValue(response.ok);return response.json();
    }));
    await img.decode();
    requireValue(img.naturalWidth===(small?1536:4096)&&img.naturalHeight*2===img.naturalWidth);
    const atlas=raster(small?1536:4096,small?768:2048);
    const g=atlas.getContext('2d',{alpha:false});
    g.drawImage(img,0,0);
    const k=atlas.width/360;
    borders.forEach((parts,index)=>{
        g.strokeStyle=index?'#93e3ff':'#ffd889';
        g.fillStyle=index?'rgba(36,177,218,.15)':'rgba(252,174,62,.14)';
        g.lineWidth=small ? .85 : 1.7;g.lineJoin='round';
        for(const poly of parts){
            g.beginPath();
            for(const ring of poly){
                for(let i=0;i<ring.length;i++){
                    const [lon,lat]=ring[i],x=k*(180+lon),y=k*(90-lat);
                    if(!i||Math.abs(lon-ring[i-1][0])>180)g.moveTo(x,y);
                    else g.lineTo(x,y);
                }
                g.closePath();
            }
            g.fill('evenodd');g.stroke();
        }
    });
    return atlas;
}

const vertex='varying vec2 pos; varying vec3 surface; void main(){pos=uv;surface=(modelMatrix*vec4(position,1.)).xyz;gl_Position=projectionMatrix*viewMatrix*vec4(surface,1.);}';
const fragment=[
    'varying vec2 pos; varying vec3 surface; uniform vec3 solar; uniform sampler2D relief; uniform float phases;',
    'void main(){',
    'vec3 normal=normalize(surface);vec3 toward=normalize(cameraPosition-surface);',
    'float rim=1.-clamp(dot(normal,toward),0.,1.);',
    'float angle=dot(normal,solar);',
    'vec3 rgb=texture2D(relief,pos).rgb;',
    'float sea=smoothstep(.044,.143,rgb.b-rgb.r);',
    'vec3 ocean=pow(rgb,vec3(2.05))*vec3(.47,.80,.88);',
    'vec3 land=pow(rgb,vec3(1.76))*vec3(1.12,1.055,1.0);',
    'vec3 base=mix(land,ocean,sea);',
    'float light=.86+.16*normal.y+.24*dot(toward,normal);',
    'float sun=smoothstep(-.15,.20,angle);',
    'vec3 shade=mix(vec3(.19,.235,.34),vec3(1.),sun);',
    'vec3 lightmap=mix(vec3(light),shade*(.92+.24*angle),phases);',
    'vec3 tint=base*lightmap;',
    'tint+=vec3(.16,.085,.03)*(1.-smoothstep(0.,.12,abs(angle)))*phases;',
    'tint+=vec3(.035,.13,.26)*pow(rim,2.5)+vec3(.44,.70,.90)*pow(rim,8.);',
    'gl_FragColor=vec4(tint,1.);}'
].join('\n');
const glow=[
    'varying vec2 pos; varying vec3 surface; uniform vec3 solar; uniform float phases;',
    'void main(){vec3 n=normalize(surface);vec3 v=normalize(cameraPosition-surface);',
    'float side=max(0.,-dot(n,v));',
    'float a=pow(smoothstep(0.,.40,side),3.)*.58;',
    'gl_FragColor=vec4(vec3(.19,.53,1.)*mix(1.,.5+.5*max(0.,dot(n,solar)),phases),a);}'
].join('\n');

export function earthSurface(view,atlas,host){
    const uniforms={solar:{value:sunlight(new Date())},phases:{value:0}};
    if(view.renderer){
        const map=new CanvasTexture(atlas);
        map.wrapS=RepeatWrapping;map.anisotropy=Math.min(4,view.renderer.capabilities.getMaxAnisotropy());
        uniforms.relief={value:map};
        const detail=host.eco?68:160;
        const geometry=new SphereGeometry(1,detail,detail/2).rotateY(-Math.PI/2);
        const land=new Mesh(geometry,new ShaderMaterial({uniforms,vertexShader:vertex,fragmentShader:fragment}));
        view.scene.add(land);
        const air=new Mesh(geometry,new ShaderMaterial({uniforms,vertexShader:vertex,fragmentShader:glow,
            side:BackSide,transparent:true,blending:AdditiveBlending,depthWrite:false}));
        air.scale.setScalar(1.055);view.scene.add(air);
    }else view.software=softwareSurface(view,atlas,uniforms);
    return {
        day:on=>{uniforms.phases.value=on?1:0;uniforms.solar.value=sunlight(new Date());view.redraw()},
        release:()=>{uniforms.relief?.value.dispose();atlas.width=atlas.height=1}
    };
}

// Inverse perspective ray/sphere intersection, bounded sample count for
// machines without WebGL. Uses the same camera, data, labels and controls.
function softwareSurface(view,atlas,uniforms){
    const src=raster(1536,768),g=src.getContext('2d',{willReadFrequently:true});
    g.drawImage(atlas,0,0,1536,768);
    const texture=g.getImageData(0,0,1536,768).data;
    src.width=src.height=1;
    const buffer=raster(1,1),out=buffer.getContext('2d');
    let frame;
    return function(ctx,width,height){
        const k=Math.min(1,Math.sqrt(127000/(width*height)));
        const w=Math.round(width*k),h=Math.round(height*k);
        if(buffer.width!==w||buffer.height!==h||!frame){
            buffer.width=w;buffer.height=h;frame=out.createImageData(w,h);
        }
        const pixels=frame.data;pixels.fill(0);
        const m=view.camera.matrixWorld.elements,ex=m[12],ey=m[13],ez=m[14];
        const d=Math.hypot(ex,ey,ez),f=h/(2*Math.tan(view.camera.fov*rad/2));
        const sun=uniforms.solar.value,phase=uniforms.phases.value;
        for(let i=0;i<h;i++)for(let j=0;j<w;j++){
            const dx=(j+.5-w/2)/f,dy=(h/2-i-.5)/f;
            const a=1+dx*dx+dy*dy,r=d*d-a*(d*d-1);
            if(r<0)continue;
            const t=(d-Math.sqrt(r))/a;
            const x=ex+t*(dx*m[0]+dy*m[4]-m[8]);
            const y=ey+t*(dx*m[1]+dy*m[5]-m[9]);
            const z=ez+t*(dx*m[2]+dy*m[6]-m[10]);
            let u=Math.floor((Math.atan2(x,z)/Math.PI+1)*768)%1536;
            let v=Math.min(767,Math.floor(Math.acos(Math.max(-1,Math.min(1,y)))*768/Math.PI));
            const off=4*(u+v*1536),at=4*(j+i*w);
            const day=phase ? .24+.80*unit(.5+3*(x*sun.x+y*sun.y+z*sun.z)):1;
            const rim=1-Math.sqrt(r/a),sea=texture[off+2]-texture[off]>27;
            const glow=95*rim*rim;
            pixels[at]=texture[off]*(sea ? .25 : .94)*day+.32*glow;
            pixels[at+1]=texture[off+1]*(sea ? .55 : .89)*day+.63*glow;
            pixels[at+2]=texture[off+2]*(sea ? .78 : .87)*day+glow;
            pixels[at+3]=255;
        }
        out.putImageData(frame,0,0);ctx.drawImage(buffer,0,0,width,height);
    };
}
