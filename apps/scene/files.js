import { $, node, choice, easeCSS } from './view.js';

const filters = {
    all:'All types',documents:'Documents',pdf:'PDF',word:'Word',slides:'Slides',
    text:'Text',sheets:'Spreadsheets',images:'Images',models:'Models'
};
function select(label, items) {
    const el=node('select');
    el.setAttribute('aria-label',label);
    for(const [key,title] of Object.entries(items)) {
        const option=node('option',title);option.value=key;el.append(option);
    }
    return el;
}
function readable(bytes){
    if(bytes<1024)return bytes+' B';
    if(bytes<1048576)return (bytes/1024).toLocaleString('en-GB',{maximumFractionDigits:1})+' KiB';
    return (bytes/1048576).toFixed(1)+' MiB';
}

export function files(host,{limit}){
    const root=$('viewport');
    document.body.dataset.immersive='files';
    root.setAttribute('aria-label','Browse local files');
    for(const id of ['parts','skip','reset','toggle','replay','mute','time','stop','reduce','eco'])$(id).hidden=true;
    const hub=node('div','','library');
    const bar=node('div','','file-search');
    const folders=node('div','','file-folders');
    const pick=choice('Choose folder',()=>host.send('directory'));pick.id='pick-files';
    const release=choice('Clear folder',()=>host.send('forget'));release.id='release-files';
    const field=node('input');field.type='search';field.autocomplete='off';field.spellcheck=false;
    field.id='file-term';field.setAttribute('aria-label','Search by filename');field.maxLength=86;field.placeholder='Filter by filename';
    const kind=select('File type',filters);kind.id='file-type';
    const query=()=>{
        if(/[|:]/.test(field.value)){notice.textContent='Use part of a name, without a path.';return}
        host.send('search',kind.value+':'+field.value.trim());
    };
    kind.onchange=query;
    field.onkeydown=e=>{if(e.key==='Enter')query()};
    const find=choice('Search',query);find.id='find-files';
    const controls=node('div','','file-controls');controls.append(field,kind,find);
    bar.append(folders,controls);
    const notice=node('p','Choose a folder to begin.','file-status');notice.setAttribute('role','status');
    const results=node('section','','file-results');results.setAttribute('aria-label','Matching files');
    const list=node('div','','file-list');
    const reader=node('div','','file-reader');reader.setAttribute('aria-label','Preview');
    const review=node('div','','file-review');review.hidden=true;review.setAttribute('role','alert');
    const content=node('div','','file-content');
    results.append(list);content.append(results,reader);
    hub.append(bar,notice,review,content);root.append(hub);

    let revision=0,selected=-1,second=-1,records=[],pages=[],busy=true;
    const item=(command,index=selected)=>host.send(command,revision+':'+index);
    function feedback(message){
        review.hidden=true;review.replaceChildren();
        notice.dataset.simple=String(message.startsWith('Read only.'));notice.textContent=message;
    }
    function reset(){
        selected=second=-1;pages=[];
        hub.dataset.open='no';hub.dataset.list='no';root.scrollTop=0;
        reader.replaceChildren();list.replaceChildren();
    }
    function menu(data){
        folders.replaceChildren();
        if(data.aliases.length) {
            const options=select('Approved search folders',{'':data.alias?'Choose another folder':data.scope||'Approved folders'});
            for(const name of data.aliases){const opt=node('option',name);opt.value=name;options.append(opt)}
            options.id='file-scope';options.value=data.alias;
            options.onchange=()=>host.send('approved',options.value);
            folders.append(options);
        }else if(data.scope)folders.append(node('strong',data.scope));
        folders.append(pick);
        if(data.scope)folders.append(release);
        controls.hidden=!data.scope && !data.term;
        field.value=data.term;kind.value=data.kind;
    }
    function renderList(){
        const top=list.scrollTop;
        list.replaceChildren();
        for (const entry of records){
            const card=node('div','','file-card');
            const button=choice('',()=>item('read',entry.id));
            button.title='Preview '+entry.name;
            button.setAttribute('aria-current',String(entry.id===selected||entry.id===second));
            button.dataset.file=entry.id;
            const label=node('div','','file-name');
            const name=node('strong',entry.name);name.dir='auto';
            label.append(name,node('span',readable(entry.bytes)+'   ·   '+entry.updated));
            button.append(node('span',entry.type,'file-tag'),label);
            card.append(button);
            if(selected!==-1 && entry.id!==selected){
                const compare=choice('Compare',()=>item('compare',entry.id));
                compare.setAttribute('aria-label','Compare '+records[selected].name+' with '+entry.name);
                compare.dataset.compare=entry.id;
                card.append(compare);
            }
            list.append(card);
        }
        list.scrollTop=top;
    }
    function empty(title,note){
        const view=node('div','','file-empty');
        view.append(node('div','','file-mark'),node('h2',title),node('p',note));
        reader.replaceChildren(view);
    }
    function renderListState(data){
        busy=false;revision=data.version;records=data.files;
        reset();menu(data);renderList();
        const count=records.length;
        feedback((count?count+(count===1?' match. ':' matches. '):'')+
            (data.limited?'Search limited. Narrow the name or choose a smaller folder. ': '')+data.message);
        results.hidden=!count;
        list.scrollTop=0;
        if(!data.scope)empty('Look inside a project','Choose a folder for this view, or use an approved search folder. Nothing is uploaded.');
        else if(!count)empty('No matching files','Try a shorter filename or change the file type.');
        else empty('Ready to preview','Select a file to see its location, read the text or inspect an image. Up to '+limit+' matches are shown.');
        hub.dataset.busy='no';
    }
    function mark(term){
        let matches=0,first;
        for(const [i,el] of [...reader.querySelectorAll('.file-page')].entries()){
            const region=el.querySelector('pre');
            if(!region)continue;
            region.replaceChildren();
            const text=pages[i].text,lower=text.toLowerCase();
            let at=0,hit;
            while(term && matches<250 && (hit=lower.indexOf(term.toLowerCase(),at))>=0){
                const tag=node('mark',text.slice(hit,hit+term.length));
                region.append(text.slice(at,hit),tag);at=hit+term.length;
                first ||=tag;matches++;
            }
            region.append(text.slice(at));
        }
        first?.scrollIntoView({block:'nearest'});
        feedback(!term?'Highlights cleared.':matches?(matches===250?'250+':matches)+' highlighted in this preview.':'No matches in the displayed text.');
    }
    function renderPage(data){
        busy=false;revision=data.version;selected=data.first;second=data.second;pages=data.pages;
        hub.dataset.busy='no';hub.dataset.open=data.wide||pages.length===2?'wide':'yes';
        hub.dataset.list='no';root.scrollTop=0;
        feedback(pages.length===2?'Comparing local previews.':'Read only. This file has not been added to chat.');
        renderList();
        const nav=node('div','','file-nav');
        const back=choice('Results',()=>host.send('back'));back.id='back-files';nav.append(back);
        const prev=choice('Previous',()=>item('read',selected-1)),next=choice('Next',()=>item('read',selected+1));
        prev.disabled=selected<=0;next.disabled=selected+1>=records.length;
        if(pages.length===1){
            if(records.length>1){
                const compare=choice('Compare',()=>{
                    const select=hub.dataset.list!=='yes';
                    hub.dataset.list=select?'yes':'no';
                    compare.textContent=select?'Back to preview':'Compare';
                    feedback(select?'Choose a second file to compare.':'Read only. This file has not been added to chat.');
                    root.scrollTop=0;
                });
                compare.id='compare-files';
                nav.append(prev,next,compare);
            }
            const size=choice(data.wide?'Split view':'Open',()=>item(data.wide?'read':'open'));
            size.id='open-file';nav.append(size);
            const show=choice('Show in folder',()=>item('reveal'));show.id='show-folder';nav.append(show);
        }
        const panel=node('div','','file-pages');panel.dataset.count=pages.length;
        for(const [position,page] of pages.entries()){
            const article=node('article','','file-page');
            const head=node('h2',page.name);head.dir='auto';
            const tag=node('p',page.path,'file-path');tag.dir='ltr';
            const meta=records[position===0?selected:second];
            article.append(head,tag,node('small',meta.type+'   ·   '+meta.updated+'   ·   '+page.note));
            if(page.image){
                const img=node('img');img.alt=page.name;
                img.src='/asset/'+host.id+'/'+page.image;
                article.append(img);
            }
            if(page.text!=null){
                const pre=node('pre',page.text);pre.dir='auto';pre.tabIndex=0;
                article.append(pre);
            }
            panel.append(article);
        }
        reader.replaceChildren(nav,panel);
        if(data.difference){
            const note=node('pre',data.difference,'file-diff');note.tabIndex=0;reader.append(note);
        }
        if(pages.some(p=>p.text)){
            const search=node('input');search.type='search';search.placeholder='Find in text';search.maxLength=86;
            search.setAttribute('aria-label',search.placeholder);search.spellcheck=false;search.autocomplete='off';
            search.oninput=()=>mark(search.value.trim());nav.append(search);
        }
        if(!host.still&&!host.eco)panel.animate([{opacity:.3,transform:'translateY(4px)'},{opacity:1,transform:'none'}],{duration:200,easing:easeCSS});
        reader.scrollTop=0;
        list.querySelector('[aria-current=true]')?.scrollIntoView({block:'nearest'});
    }
    function control(key,data){
        if(key==='fileList'){renderListState(data);return}
        if(key==='fileBusy'){
            busy=true;hub.dataset.busy='yes';revision=data.version;feedback(data.label);reset();
            const cancel=choice('Cancel',()=>host.send('back'));cancel.id='cancel-files';notice.append(' ',cancel);
            results.hidden=true;empty(data.label,'');return;
        }
        if(key==='fileRead'){results.hidden=false;renderPage(data);return}
        if(key==='fileFeedback'){feedback(data);return}
        if(key==='fileHighlight'){mark(data);return}
        if(key==='fileConfirm'){
            review.hidden=false;
            hub.dataset.list='no';root.scrollTop=0;
            const no=choice('Cancel',()=>item('refuse'));no.id='keep-local';
            const yes=choice('Open Explorer',()=>item('proceed'));yes.id='confirm-folder';
            review.replaceChildren(node('strong','Open its folder in Windows Explorer?'),node('p',data),no,yes);
            no.focus();
        }
    }
    return {control,shot(){},key(event){
        if(busy||!review.hidden||!records.length)return false;
        if(event.key==='ArrowRight'&&selected+1<records.length){item('read',selected+1);return true}
        if(event.key==='ArrowLeft'&&selected>0){item('read',selected-1);return true}
        return false;
    },dispose(){reset();records=[];hub.remove();$('reduce').hidden=$('eco').hidden=false;}};
}
