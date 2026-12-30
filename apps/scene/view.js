import {
    Scene, PerspectiveCamera, WebGLRenderer, ACESFilmicToneMapping, Vector3, Vector2,
    MathUtils, Raycaster, Matrix4
} from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';

export const $=id=>document.getElementById(id);
export function node(tag,text='',className=''){
    const e=document.createElement(tag);
    if(text!=='') e.textContent=text;
    if(className)e.className=className;
    return e;
}
export function press(id,state){$(id).setAttribute('aria-pressed',String(state))}
export function requireValue(ok){ if(!ok)throw Error('Unavailable scene data'); }
export function choice(name,action){
    const b=node('button',name);b.onclick=action;return b;
}
export const unit=x=>MathUtils.clamp(x,0,1);
// The same short response, smooth camera and zero-acceleration part
// curves as the native SurfaceMotion. Timing belongs to the host clock.
export const ease=t=>1-(1-unit(t))**3;
export const smooth=t=>{t=unit(t);return t*t*(3-2*t)};
export const pace=t=>{t=unit(t);return t*t*t*(10+t*(6*t-15))};
export const easeCSS='cubic-bezier(.33333,1,.66667,1)';

export function makeView(host,{fov=31,pan=true,software=false}={}){
    const root=$('viewport');
    const scene=new Scene(),camera=new PerspectiveCamera(fov,1,.004,300);
    const canvas=node('canvas');
    root.replaceChildren(canvas);
    let renderer=null,ctx=null;
    const gl=!software&&canvas.getContext('webgl2',{alpha:true,antialias:!host.eco,powerPreference:'low-power'});
    if(gl){
        renderer=new WebGLRenderer({canvas,context:gl,alpha:true,antialias:!host.eco});
        renderer.toneMapping=ACESFilmicToneMapping;
        renderer.toneMappingExposure=1.02;
        canvas.addEventListener('webglcontextlost',e=>{e.preventDefault();host.fallback()});
    } else {
        ctx=canvas.getContext('2d');
        requireValue(ctx);
    }
    root.dataset.backend=gl?'WebGL 2':'Software';
    const controls=new OrbitControls(camera,canvas);
    controls.enablePan=pan;
    controls.enableDamping=false;
    controls.minDistance=.14;controls.maxDistance=18;
    const ray=new Raycaster(),pointer=new Vector2();
    let width=0,height=0,raf=0,dirty=true,last=0,moved=false,destroyed=false;
    let labelSide=1;
    const view={
        root,canvas,scene,camera,controls,renderer,ctx,
        get width(){return width},get height(){return height},
        redraw(){dirty=true;if(!raf&&!destroyed)raf=requestAnimationFrame(draw)},
        size(){
            width=Math.max(2,root.clientWidth);height=Math.max(2,root.clientHeight);
            camera.aspect=width/height;
            camera.updateProjectionMatrix();
            if(renderer) {
                // Fixed pixel budget also bounds a fullscreen resize on a 4K monitor.
                const max=host.eco?720000:2500000;
                const ratio=Math.min(devicePixelRatio,host.eco?1:1.75,Math.sqrt(max/(width*height)));
                if(renderer.getPixelRatio()!==ratio)renderer.setPixelRatio(ratio);
                renderer.setSize(width,height,false);
            } else {canvas.width=width;canvas.height=height}
            if(view.onSize)view.onSize();
            view.redraw();
        },
        look(yaw,pitch,distance,target=new Vector3()){
            const phi=MathUtils.degToRad(pitch),theta=MathUtils.degToRad(yaw);
            view.eye(new Vector3(Math.sin(theta)*Math.cos(phi),Math.sin(phi),Math.cos(theta)*Math.cos(phi))
                .multiplyScalar(distance).add(target),target);
        },
        eye(position,target=new Vector3()){
            controls.target.copy(target);
            camera.position.copy(position);
            camera.lookAt(target);controls.update();view.redraw();
        },
        label(text,point){
            const label=$('label');
            if(!text || !point){ label.hidden=true;return }
            const p=point.clone().project(camera);
            label.hidden=Math.abs(p.x)>1||Math.abs(p.y)>1||Math.abs(p.z)>1;
            if(label.hidden)return;
            // Keep the name outside the selection. Leave just a fine leader on
            // the part, anchored to the projected centre even during separation.
            const x=(1+p.x)*width/2,y=(1-p.y)*height/2;
            if(label.textContent!==text){
                label.textContent=text;
                labelSide=p.x>0?-1:1;
            }
            const w=label.offsetWidth,h=label.offsetHeight,tools=$('tools');
            const top=tools.offsetTop+tools.offsetHeight+7,bottom=height-$('legend').offsetHeight-h-22;
            if(width<w+14||top>bottom){label.hidden=true;return}
            const gap=MathUtils.clamp(width*.165,48,190);
            if(labelSide>0 && x+w+gap>width-10 && x>width*.54)labelSide=-1;
            else if(labelSide<0 && x-w-gap<10 && x<width*.46)labelSide=1;
            const left=MathUtils.clamp(x+(labelSide>0?gap:-gap-w),7,width-w-7);
            const lift=Math.min(56,height*.16);
            const yAim=y-lift-h<top ? y+lift : y-lift-h;
            const y0=MathUtils.clamp(yAim,top,bottom);
            const dx=x-left,dy=y-y0;
            const x1=MathUtils.clamp(dx,0,w),y1=MathUtils.clamp(dy,0,h);
            if(Math.hypot(dx-x1,dy-y1)<12){label.hidden=true;return}
            label.style.transform='translate('+Math.round(left)+'px,'+Math.round(y0)+'px)';
            label.style.setProperty('--pin-x',dx+'px');
            label.style.setProperty('--pin-y',dy+'px');
            label.style.setProperty('--length',Math.hypot(x1-dx,y1-dy)+'px');
            label.style.setProperty('--angle',Math.atan2(y1-dy,x1-dx)+'rad');
        },
        dispose(){
            destroyed=true;cancelAnimationFrame(raf);
            observer.disconnect();controls.dispose();
            const resources=new Set();
            scene.traverse(o=>{
                if(o.geometry)resources.add(o.geometry);
                for(const m of [o.material].flat()) if(m){
                    for(const v of Object.values(m))if(v?.isTexture)resources.add(v);
                    resources.add(m);
                }
            });
            if(scene.environment) resources.add(scene.environment);
            resources.forEach(o=>o.dispose());
            if(renderer){renderer.dispose();renderer.forceContextLoss()}
            canvas.remove();
        }
    };
    function draw(t){
        raf=0;
        if(destroyed||document.hidden)return;
        // 120 and 144 Hz displays should not miss a whole extra frame at 14 ms.
        if(last && t-last<(host.eco||ctx?45:12.5)){raf=requestAnimationFrame(draw);return}
        const dt=Math.min(.1,(t-last)/1000);last=t;
        if(!host.still&&!view.fixed) controls.enableDamping=true;
        else controls.enableDamping=false;
        controls.dampingFactor=.14;
        if(view.animate?.(dt,t))dirty=true;
        const changed=controls.update();
        if(dirty||changed){
            dirty=false;
            if(renderer)renderer.render(scene,camera);
            else {
                scene.updateMatrixWorld();camera.updateMatrixWorld();
                ctx.clearRect(0,0,width,height);
                view.software?.(ctx,width,height);
            }
            view.overlay?.();
            host.painted(t,renderer?.info);
        }
        if(changed||dirty||view.animating?.())view.redraw();
    }
    const observer=new ResizeObserver(view.size);
    let start=new Vector2();
    canvas.addEventListener('pointerdown',e=>{
        root.focus({preventScroll:true});start.set(e.clientX,e.clientY);moved=false;
    });
    canvas.addEventListener('pointermove',e=>{
        if(e.buttons && Math.hypot(e.clientX-start.x,e.clientY-start.y)>4)moved=true;
    });
    controls.addEventListener('start',()=>{host.manual();view.onManual?.()});
    controls.addEventListener('change',view.redraw);
    canvas.addEventListener('click',e=>{
        if(moved||!view.pick)return;
        const r=canvas.getBoundingClientRect();
        pointer.set(2*(e.clientX-r.left)/width-1,1-2*(e.clientY-r.top)/height);
        ray.setFromCamera(pointer,camera);
        view.pick(ray,e);
    });
    observer.observe(root);view.size();
    return view;
}

// On adapters without WebGL, use the same parts, projection and picking. Depth
// ordering is approximate and the render budget deliberately conservative.
export function paintMesh(ctx,view,meshes){
    const vp=new Matrix4().multiplyMatrices(view.camera.projectionMatrix,view.camera.matrixWorldInverse);
    const batch=[],projected=new Vector3(),normal=new Vector3();
    const matrix=new Matrix4();
    for(const mesh of meshes){
        if(!mesh.visible)continue;
        const pos=mesh.geometry.attributes.position,n=mesh.geometry.attributes.normal;
        const selected=mesh.material.emissiveIntensity>0;
        matrix.multiplyMatrices(vp,mesh.matrixWorld);
        const stride=3*Math.max(1,Math.ceil(pos.count/(meshes.length>50?3000:36000)));
        for(let i=0;i+2<pos.count;i+=stride){
            const triangle=[];let z=0,valid=true;
            for(let j=0;j<3;j++){
                projected.fromBufferAttribute(pos,i+j).applyMatrix4(matrix);
                if(Math.abs(projected.z)>1){valid=false;break}
                triangle.push((projected.x+1)*view.width/2,(1-projected.y)*view.height/2);
                z+=projected.z;
            }
            if(!valid)continue;
            normal.fromBufferAttribute(n,i).transformDirection(mesh.matrixWorld);
            const y=28+Math.round(43*Math.abs(normal.x*.65+normal.y*.54+normal.z*.52));
            const fill=selected?'#ffc262':mesh.userData.finish==='brass'?'hsl(37 64% '+y+'%)':'hsl(213 10% '+y+'%)';
            batch.push([z,triangle,fill,mesh.material.opacity]);
        }
    }
    batch.sort((a,b)=>b[0]-a[0]);
    for(const [,p,fill,a] of batch){
        ctx.beginPath();ctx.moveTo(p[0],p[1]);ctx.lineTo(p[2],p[3]);ctx.lineTo(p[4],p[5]);ctx.closePath();
        ctx.globalAlpha=a;ctx.fillStyle=ctx.strokeStyle=fill;
        ctx.fill();if(a===1){ctx.lineWidth=.65;ctx.stroke()}
    }
    ctx.globalAlpha=1;
}
