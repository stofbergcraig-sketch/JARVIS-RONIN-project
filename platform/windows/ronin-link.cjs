'use strict';
// Ephemeral transport for ONE review client. Not a gateway to agent tools.
// The Windows parent owns all decisions, the timer and the process lifetime.
const http = require('node:http');
const crypto = require('node:crypto');
const readline = require('node:readline');
const net = require('node:net');

const host = '127.0.0.1';
const phone = process.env.RONIN_PHONE === '1';
const tail = new net.BlockList();
tail.addSubnet('100.64.0.0',10);
tail.addSubnet('fd7a:115c:a1e0::',48,'ipv6');
let remote, device;
let origin, authority, pending, paired = false, busy = false;
let credit = 5;
let secret = String(crypto.randomInt(100000000, 1000000000));
let ticket = '';
let next = 0;
const finish = () => process.exit(0);
const equal = (a, b) => {
    const actual = Buffer.from(a), expected = Buffer.from(b);
    return actual.length === expected.length && crypto.timingSafeEqual(actual, expected);
};
const parent = readline.createInterface({ input: process.stdin, terminal: false, crlfDelay: Infinity });
parent.on('close',finish);
parent.on('line',line => {
    if(phone && !remote && line.length<320){
        const name = JSON.parse(line).authority;
        if(typeof name!=='string'||!/^[a-z0-9-]{1,63}\.[a-z0-9-]{1,63}\.ts\.net:8755$/.test(name))return finish();
        remote=name;
        origin='https://'+remote;
        return;
    }
    if (!pending || line.length > 48000) return finish();
    const deliver = pending; pending = null;
    deliver(JSON.parse(line));
});
function call(op, value) {
    return new Promise(resolve => {
        if (pending) return finish();
        const deadline = setTimeout(finish, 7000);
        pending = result => {
            clearTimeout(deadline);
            resolve(result);
        };
        process.stdout.write(JSON.stringify({op,value})+'\n');
    });
}

function reply(res, status, data, type = 'application/json; charset=utf-8') {
    res.writeHead(status, {
        'Content-Type':type,
        'Cache-Control':'no-store',
        'Content-Security-Policy':"default-src 'none'; frame-ancestors 'none'; base-uri 'none'; script-src 'self'; style-src 'self'; img-src 'self'; connect-src 'self'; form-action 'none'; object-src 'none'",
        'X-Frame-Options':'DENY',
        'Referrer-Policy':'no-referrer',
        'X-Content-Type-Options':'nosniff',
        'Cross-Origin-Opener-Policy':'same-origin',
        'Cross-Origin-Resource-Policy':'same-origin',
        'Permissions-Policy':'camera=(), microphone=(), geolocation=(), clipboard-read=(), display-capture=()',
        'Connection':'close'
    });
    res.end(data);
}
const deny = (res,status=403) => reply(res,status,'{}');
// Loopback only. In phone mode a temporary private Serve proxy is also
// required. Never trust a web header in place of the PIN and owner approval.
function peer(req){
    const h=req.headers;
    if(!phone)return h.host===authority && !Object.keys(h).some(key=>/^(?:x-forwarded-|forwarded$|tailscale-)/.test(key)) ? 'pc' : null;
    const user=h['tailscale-user-login'], ip=h['x-forwarded-for'];
    if(!remote || (h.host!==authority && h.host!==remote) || 'tailscale-funnel-request' in h ||
       h['x-forwarded-host']!==remote || h['x-forwarded-proto']!=='https' ||
       !user || user.length>320 || /[,\s]/.test(user) || !ip ||
       !net.isIP(ip) || !tail.check(ip,net.isIP(ip)===4?'ipv4':'ipv6'))return null;
    return user+'\n'+ip;
}
async function handle(req, res) {
    const h = req.headers, clientId=peer(req);
    if (req.socket.remoteAddress !== host || req.socket.localAddress !== host ||
        !clientId || (device && device!==clientId) || h['transfer-encoding'] || h['content-encoding'] || h.expect ||
        (h.origin && h.origin !== origin) || (h['sec-fetch-site'] && !['none','same-origin'].includes(h['sec-fetch-site'])))
        return deny(res);
    const endpoint = req.url;
    if (req.method === 'GET' && !h['content-length']) {
        if (endpoint === '/') return reply(res,200,phone?phonePage:page,'text/html; charset=utf-8');
        if (endpoint === '/wing.png') return reply(res,200,Buffer.from('__EMBLEM_PNG__','base64'),'image/png');
        if (endpoint === '/client.js') return reply(res,200,client,'application/javascript; charset=utf-8');
        if (endpoint === '/style.css') return reply(res,200,style,'text/css; charset=utf-8');
        return deny(res,404);
    }
    if (req.method !== 'POST' || h.origin !== origin || h['content-type'] !== 'application/json' ||
        !/^[1-9]\d{0,3}$/.test(h['content-length']) || Number(h['content-length']) > 1024 ||
        !['/join','/state','/ask','/cancel','/withdraw','/end'].includes(endpoint) && !(phone && endpoint==='/mute'))return deny(res);
    const join = endpoint === '/join';
    if (join ? (paired || credit <= 0) : (!paired || !equal(h.authorization || '', 'Bearer '+ticket)))
        return deny(res,401);
    let data;
    try {
        let body='';
        req.setEncoding('utf8');
        for await(const part of req)body+=part;
        data=JSON.parse(body);
        if (!data || typeof data!=='object' || Array.isArray(data))return deny(res,400);
    } catch {return deny(res,400);}
    const value = typeof data.value==='string' ? data.value.trim() : '';
    if (!/^[^\x00-\x1f\x7f\u200b-\u200f\u202a-\u202e\u2066-\u2069]{0,220}$/u.test(value) ||
        (endpoint==='/mute' && value!=='') ||
        (endpoint === '/cancel' && !/^[0-9a-f]{32}$/.test(value)) ||
        (endpoint === '/ask' && !value))return deny(res,400);
    if (busy || (performance.now()<next && !['/end','/withdraw'].includes(endpoint)))return deny(res,429);
    // Recheck after reading the payload. A competing join may already be complete.
    if (join && (paired || credit<=0 || !equal(value,secret))) {
        if (!paired && --credit <= 0) res.once('finish',finish);
        return deny(res,401);
    }
    busy=true;
    try {
        let arg=value;
        if (join) {
            device=clientId;
            paired=true;
            secret='';
            ticket=crypto.randomBytes(32).toString('hex');
            arg=String(crypto.randomInt(1000,10000));
        }
        const result=await call(endpoint.slice(1),arg);
        if(result.phase==='ended')res.once('finish',finish);
        else if(join){result.ticket=ticket;result.match=arg;}
        reply(res,200,JSON.stringify(result));
        next=performance.now()+120;
    } finally {busy=false;}
}
const server=http.createServer({
    maxHeaderSize:8192,headersTimeout:4000,requestTimeout:6000,
    requireHostHeader:true,connectionsCheckingInterval:1200
},(req,res)=>{handle(req,res).catch(finish);});
server.maxConnections=6;
server.maxRequestsPerSocket=1;
server.setTimeout(6000,socket=>socket.destroy());
server.on('checkContinue',(_,res)=>deny(res));
server.on('clientError',(_,socket)=>socket.destroy());
server.on('error',finish);
server.listen({host,port:0,exclusive:true},()=>{
    const bind=server.address();
    if(bind.address!==host || bind.family!=='IPv4')return finish();
    authority=host+':'+bind.port;
    origin='http://'+authority;
    process.stdout.write(JSON.stringify({op:'ready',port:bind.port,value:secret})+'\n');
});
setTimeout(finish,18*60000).unref();

const page = `<!doctype html>
<html lang="en-GB"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>RONIN · Local link</title>
<link rel="stylesheet" href="/style.css"><script src="/client.js" defer></script>
</head>
<body><main>
<header><img class="sigil" alt="" src="/wing.png"><div><b>R.O.N.I.N.</b><small>LOCAL LINK</small></div>
<button id="end" hidden>Disconnect</button></header>
<p id="status" role="status">This page works on this PC only.</p>
<section id="join"><h1>Link with Mission control</h1>
<p>Type the one-time code shown on your PC. Check the matching number there before you approve.</p>
<form id="pair" autocomplete="off"><label for="code">Pairing code</label><div class="row">
<input id="code" type="text" inputmode="numeric" pattern="[0-9]{9}" maxlength="9" required autocomplete="one-time-code" spellcheck="false">
<button class="accent">Link</button></div></form></section>
<section id="check" hidden><h1>Confirm on your PC</h1><output id="match"></output>
<p>Approve only if this number matches. The code will expire shortly.</p></section>
<div id="desk" hidden>
<section><h1>Workshop</h1><div id="jobs"></div>
<p id="action" role="status"></p><button id="withdraw" hidden>Withdraw request</button>
<button id="mute" hidden>Mute Ronin speech</button></section>
<section id="chat" hidden><h1>Shared conversation</h1>
<p>Only this session, also visible on the PC. No desktop tools, files or saved chats.</p>
<div id="thread" role="log" aria-live="polite"></div>
<form id="ask" autocomplete="off"><label for="question">Ask Ronin</label><div class="row">
<input id="question" placeholder="Who are you?" maxlength="220" required spellcheck="false" autocomplete="off">
<button class="accent">Send</button></div></form></section>
</div><footer>Local only &nbsp; / &nbsp; No recording or cloud sync</footer>
</main></body></html>`;
const phonePage=page.replace('Local link','Phone companion').replace('LOCAL LINK','PHONE')
    .replace('This page works on this PC only.','Private link · One phone · 15 minutes')
    .replace('Link with Mission control','Connect to your PC')
    .replace('Local only','Private session');
const style = `
:root{font:16px/1.5 system-ui,sans-serif;color-scheme:dark;background:#080808;color:#faf6ee;--ink:#d4c9b9;--gold:#f4c77a}
*{box-sizing:border-box;overflow-wrap:anywhere}
[hidden]{display:none!important}
body{margin:0;background:radial-gradient(ellipse at 50% -120px,#392915 0,transparent 62%) no-repeat;min-height:100vh}
main{max-width:548px;margin:auto;padding:22px 15px}
header,.row,.job{display:flex;align-items:center;gap:10px}
header{padding:6px;gap:15px}header b{letter-spacing:.14em}header small{display:block;color:var(--gold);font-size:10px;letter-spacing:.3em}
.sigil{width:47px;height:37px;object-fit:contain}
#end,.job button{margin-left:auto;flex-shrink:0}
section{background:linear-gradient(145deg,#1e1a14ce,#121110 70%);padding:clamp(16px,4vw,24px);border:1px solid #393022;border-radius:20px;margin:18px 0}
h1{font-size:1.3rem;font-weight:590;margin:0 0 12px;line-height:1.17}
p,.job span{font-size:.95rem;color:var(--ink)}
.job{flex-wrap:wrap;border-top:1px solid #343029;padding:14px 0}
.job>div{min-width:7em;flex:1}
.job span{display:block;font-size:.84rem}
label,#thread b{display:block;font-size:.84rem;margin:14px 0 6px;color:var(--gold)}
#status,footer{padding:0 6px;font-size:.87rem;color:var(--ink)}
#thread{max-height:41vh;overflow-y:auto}
#thread p{margin:0;white-space:pre-wrap;color:inherit}
#match{font:600 38px system-ui;letter-spacing:.17em;color:var(--gold)}
button,input{font:inherit;padding:9px 13px;min-height:44px;border-radius:12px;border:1px solid #4b4233;color:inherit}
button{cursor:pointer;background:#211e18;font-size:.94rem}
input{flex:1;min-width:0;background:#0b0a09}
.accent{color:#21170a;font-weight:600;background:linear-gradient(130deg,#ebaf52,#ffe4ac)}
button:disabled{opacity:.6;cursor:default}
:focus-visible{outline:2px solid #ffe5af;outline-offset:2px}
@media(prefers-reduced-motion:no-preference) and (forced-colors:none){
 button:enabled{transition:transform .175s cubic-bezier(.33333,1.26667,.66667,1)}
 button:enabled:focus-visible{transform:translateY(-1px)}
 @media(hover:hover){button:enabled:hover{transform:translateY(-1px)}}
 button:enabled:active{transform:translateY(1px) scale(.95);transition:.082s transform cubic-bezier(.33333,1,.66667,1)}
}
footer{text-align:center;margin-top:25px}
@media(forced-colors:active){section{border-color:CanvasText}}
`;

function clientMain(){
    'use strict';
    const $=id=>document.getElementById(id);
    let ticket='',poll,closed=false,previous='',history='',tail=Promise.resolve(),joining=false;
    const clear=note=>{
        closed=true;clearTimeout(poll);ticket=history=previous='';
        $('code').value=$('question').value=$('match').textContent='';
        $('thread').replaceChildren();$('jobs').replaceChildren();
        for(const id of ['desk','join','check','end'])$(id).hidden=true;
        $('status').textContent=note;
    };
    function jobView(state){
        const next=JSON.stringify([state.jobs,state.canCancel,state.pending]);
        if(previous===next)return;
        previous=next;
        const items=state.jobs.map(job=>{
            const row=document.createElement('div'),title=document.createElement('div'),phase=document.createElement('span');
            row.className='job';title.textContent=job.label;
            phase.textContent=job.phase+(job.total?' · '+job.done+' / '+job.total:'');
            title.append(phase);row.append(title);
            if(state.canCancel&&job.active&&!state.pending){
                const button=document.createElement('button');
                button.textContent='Request stop';
                button.onclick=()=>send('cancel',job.id);
                row.append(button);
            }
            return row;
        });
        $('jobs').replaceChildren(...(items.length ? items : ['No active jobs.']));
    }
    function draw(state){
        if(state.phase==='ended')return clear('Link closed. Start a new one on the PC.');
        $('join').hidden=true;$('end').hidden=false;
        if(state.phase==='review'){
            $('check').hidden=false;
            $('status').textContent='Waiting for approval on the PC.';
            return;
        }
        $('check').hidden=true;$('match').textContent='';
        $('desk').hidden=false;
        const mins=Math.floor(state.seconds/60);
        $('status').textContent='Connected to this PC   ·   '+mins+':'+String(state.seconds%60).padStart(2,'0')+' remaining';
        $('action').textContent=state.notice || '';
        $('withdraw').hidden=!state.pending;
        $('mute').hidden=!state.canMute;
        $('chat').hidden=!state.text;
        jobView(state);
        if(history===state.thread)return;
        history=state.thread;
        const thread=$('thread');
        thread.replaceChildren();
        for(const line of history.split('\n')){
            const split=line.indexOf('  ');
            if(split<0)continue;
            const label=document.createElement('b'),p=document.createElement('p');
            label.textContent=line.slice(0,split);p.textContent=line.slice(split+2);
            thread.append(label,p);
        }
        thread.scrollTop=thread.scrollHeight;
    }
    async function request(op,value){
        if(closed)return;
        const headers={'Content-Type':'application/json'};
        if(ticket)headers.Authorization='Bearer '+ticket;
        const response=await fetch('/'+op,{method:'POST',headers,
            body:JSON.stringify({value}),credentials:'omit',cache:'no-store',redirect:'error',
            mode:'same-origin',signal:AbortSignal.timeout(7500)});
        if(closed)return;
        if(!response.ok){
            if(response.status===401&&op==='join'){
                $('status').textContent='Code invalid or no longer available.';
                $('code').focus();
                return;
            }
            if(response.status===400||response.status===429){
                $('status').textContent=response.status===400?'Use one short line of text.':'Please try again in a moment.';
                return;
            }
            throw new Error();
        }
        const data=await response.json();
        if(closed)return;
        if(op==='join'&&data.ticket){
            ticket=data.ticket;$('match').textContent=data.match;
        }
        if(op==='ask'&&$('question').value===value)$('question').value='';
        draw(data);
    }
    function send(op,value=''){
        clearTimeout(poll);
        tail=tail.then(()=>request(op,value)).catch(()=>clear('Link unavailable. Check Ronin on your PC.')).then(()=>{
            if(!closed&&ticket){
                clearTimeout(poll);
                poll=setTimeout(()=>send('state'),1400);
            }
            return new Promise(done=>setTimeout(done,150));
        });
        return tail;
    }
    $('pair').onsubmit=event=>{
        event.preventDefault();
        if(joining)return;
        joining=true;
        send('join',$('code').value).finally(()=>{joining=false;});
        $('code').value='';
    };
    $('ask').onsubmit=event=>{
        event.preventDefault();
        const field=$('question'),submit=$('ask').querySelector('button');
        if(!field.value.trim()||submit.disabled)return;
        submit.disabled=true;
        send('ask',field.value).finally(()=>{submit.disabled=false;});
    };
    $('end').onclick=()=>send('end');
    $('withdraw').onclick=()=>send('withdraw');
    $('mute').onclick=()=>send('mute');
    window.addEventListener('pagehide',()=>{
        if(ticket&&!closed)fetch('/end',{method:'POST',mode:'same-origin',credentials:'omit',keepalive:true,redirect:'error',
            headers:{'Content-Type':'application/json',Authorization:'Bearer '+ticket},body:'{}'}).catch(()=>{});
        clear('Page closed. Start a new link on the PC.');
    });
}
const client='('+clientMain.toString()+')();';
