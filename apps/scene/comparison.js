import {$,node,choice,requireValue,easeCSS} from './view.js';

const format=n=>n.toLocaleString('en-GB',{maximumFractionDigits:2});
export function comparison(host,{series,books,test}){
    requireValue(books.length===2 && series.length<=7);
    const root=$('viewport');
    root.dataset.layout='compare';
    root.setAttribute('aria-label','Side by side comparison. Choose a criterion to inspect its meaning.');
    $('parts').textContent='Sources';$('inspect-title').textContent='References';
    const sheet=node('div','','bench');
    const deck=node('div','','bench-cards');
    const ids=new Map();
    const show=id=>{ host.manual();host.send('chapter',id) };
    const read=(id,caption)=> {
        const link=choice(caption+' ↗',()=>{host.manual();host.send('cite',id)});
        link.dataset.source=id;
        return link;
    };
    for(const [index,book] of books.entries()){
        const entry=node('article','','bench-card');
        const head=node('div','','book-head');
        const label=index?'B':'A';
        const source=read(book.id,book.source.replace(/^www\./,''));
        source.title=book.date;
        source.setAttribute('aria-label','Open source for '+book.name);
        head.append(node('b',label),node('h3',book.name));
        entry.append(head,node('p',book.note),source);
        ids.set(book.id,entry);deck.append(entry);
        const cite=node('div','','citation');
        cite.append(node('small',label+'  /  '+book.date),node('strong',book.name),
            node('p',book.note),read(book.id,book.source));
        $('details').append(cite);
    }
    if(!series.length)deck.classList.add('expanded');
    sheet.append(deck);
    let resizing=0;
    const resize=new ResizeObserver(()=>{
        cancelAnimationFrame(resizing);
        resizing=requestAnimationFrame(()=>ids.get(root.dataset.selected)?.scrollIntoView({block:'nearest'}));
    });
    resize.observe(sheet);
    if(test){
        const reference=read('test',test);
        reference.className='test-link';sheet.append(reference);
        const cite=node('div','','citation');
        cite.append(node('small','Measurement'),node('strong','Geekbench 6.2'),
            node('p','Raspberry Pi · 20 Oct 2023. Means from repeated tests. Pi 5 results use the 4 KB page size. Higher scores are better.'),
            read('test','Benchmark report'));
        $('details').append(cite);
    }
    if(!series.length && books.some(b=>b.source==='en.wikipedia.org')){
        const notice='Wikipedia contributors · excerpts shortened · CC BY-SA 4.0';
        sheet.append(node('p',notice,'bench-note'));
        $('details').append(node('p',notice));
    }
    const metrics=node('div','','metrics');
    for(const row of series){
        const {a,b,id,label,unit}=row;
        requireValue(a>=0 && b>=0 && Number.isFinite(a+b) && a+b>0);
        const max=Math.max(a,b);
        const line=choice('',()=>show(id));line.className='metric';line.id=id;
        const title=node('div','','criterion');
        title.append(node('strong',label),node('span',unit));
        line.append(title);
        const panel=node('div','','bar-pair');
        for(const [i,n] of [a,b].entries()){
            const item=node('div','','observation');
            const track=node('div','','track');
            const bar=node('div','','length');
            bar.style.width=(100*n/max)+'%';track.append(bar);
            if(!host.still&&!host.eco)bar.animate([{transform:'scaleX(0)'},{transform:'scaleX(1)'}],
                {duration:430,delay:ids.size*52,fill:'backwards',easing:easeCSS});
            item.append(node('b',i?'B':'A'),track,node('span',format(n)));panel.append(item);
        }
        const delta=node('div','','delta');
        delta.append(node('strong',format(Math.abs(a-b))+' '+unit),node('span',a===b?'Equal':(a>b?'A':'B')+' higher'));
        line.setAttribute('aria-label',label+'. '+books[0].name+' '+format(a)+' '+unit+', '+books[1].name+' '+format(b)+' '+unit+'.');
        line.append(panel,delta);
        ids.set(id,line);metrics.append(line);
    }
    if(series.length)sheet.append(metrics,node('p','Each row starts at zero and ends at its larger value. Compare bars within a row.','bench-note'));
    root.append(sheet);
    const reset=()=>{host.manual();host.send('seek','0');highlight('');sheet.scrollTop=0;host.inspect(false)};
    function highlight(key){
        for(const [id,line] of ids)line.setAttribute('aria-current',String(id===key));
        root.dataset.selected=key;
        host.select(key);
        if(!key){sheet.scrollTop=0;return}
        const selected=ids.get(key);
        if(selected)selected.scrollIntoView({block:'nearest',behavior:host.still||host.eco?'instant':'smooth'});
    }
    return {
        reset,
        shot(e){highlight(e.highlight)},
        key(e){
            if(!['ArrowDown','ArrowUp'].includes(e.key)||!series.length)return false;
            let i=series.findIndex(row=>row.id===root.dataset.selected);
            show(series[Math.max(0,Math.min(series.length-1,e.key==='ArrowDown'?i+1:i-1))].id);
            return true;
        },
        dispose(){resize.disconnect();cancelAnimationFrame(resizing);sheet.remove()}
    };
}
