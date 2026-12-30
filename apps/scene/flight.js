import {Vector3} from 'three';
import {xyz,coords} from './earth-surface.js';
import {node,unit} from './view.js';

// A unit tangent at A avoids longitude interpolation and the long way round
// the date line. Exactly opposite endpoints have no unique shortest arc.
export function greatCircle(a,b){
    const start=xyz(a.lon,a.lat),end=xyz(b.lon,b.lat);
    const dot=Math.max(-1,Math.min(1,start.dot(end)));
    const omega=Math.acos(dot);
    const tangent=end.clone().addScaledVector(start,-dot);
    if(tangent.lengthSq()<1e-20){
        tangent.crossVectors(start,Math.abs(start.y)>.9?new Vector3(1,0,0):new Vector3(0,1,0));
    }
    tangent.normalize();
    return (t,target=new Vector3())=>{
        if(t<=0)return target.copy(start);
        if(t>=1)return target.copy(end);
        return target.copy(start).multiplyScalar(Math.cos(omega*t)).addScaledVector(tangent,Math.sin(omega*t));
    };
}

// A depth-tested geographic line. The moving light is progress through the
// explanation, deliberately neither an aircraft nor a reported position.
export function trace(view,a,b){
    const line=greatCircle(a,b);
    const path=Array.from({length:201},(_,i)=>line(i/200));
    const canvas=node('canvas','','great-circle');
    const brush=canvas.getContext('2d');
    canvas.setAttribute('aria-hidden','true');
    view.root.append(canvas);
    const temp=new Vector3();
    function project(p){
        if(p.dot(view.camera.position)<1)return false;
        temp.copy(p).project(view.camera);
        temp.set((temp.x+1)*view.width/2,(1-temp.y)*view.height/2,0);
        return true;
    }
    return {
        at(t){return coords(line(unit(t)))},
        draw(ratio){
            const dpr=Math.min(devicePixelRatio,1.5,Math.sqrt(1600000/(view.width*view.height)));
            const w=Math.floor(dpr*view.width),h=Math.floor(dpr*view.height);
            if(canvas.width!==w||canvas.height!==h){
                canvas.width=w;canvas.height=h;
                brush.setTransform(dpr,0,0,dpr,0,0);
            }
            brush.clearRect(0,0,view.width+1,view.height+1);
            brush.lineCap='round';
            function stroke(count,colour,width){
                let visible=false;
                brush.beginPath();
                for(let i=0;i<=count;i++){
                    if(!project(path[i])){visible=false;continue}
                    if(visible)brush.lineTo(temp.x,temp.y);
                    else brush.moveTo(temp.x,temp.y);
                    visible=true;
                }
                brush.lineWidth=width;brush.strokeStyle=colour;brush.stroke();
            }
            stroke(200,'#0313289c',4.5);
            brush.setLineDash([3,6]);stroke(200,'#e3f8ff',1.5);
            brush.setLineDash([]);
            if(ratio>0)stroke(Math.round(ratio*200),'#ffca65',2.7);
            if(ratio>0&&ratio<1&&project(line(ratio))){
                brush.fillStyle='#fff6ca';brush.shadowBlur=14;brush.shadowColor='#ffa128';
                brush.beginPath();brush.arc(temp.x,temp.y,4.5,0,Math.PI*2);brush.fill();brush.shadowBlur=0;
            }
            view.root.dataset.fraction=ratio.toFixed(4);
        }
    };
}
