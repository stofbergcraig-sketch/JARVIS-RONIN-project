// Static read-only tour program. The host passes a local action, position
// and per-window marker only. Nothing from a page becomes executable code.
(options => {
  'use strict';
  const marker = options.marker;
  if (!/^[a-f0-9]{32}$/.test(marker)) return null;
  const own = 'ronin-reading-ring[data-note="' + marker + '"]';
  for (const node of document.querySelectorAll(own)) node.remove();
  if (options.action === 'clear') return { state: 'clear' };
  if (location.protocol !== 'https:' || document.visibilityState !== 'visible') return null;
  const visible = node => {
    const box = node.getBoundingClientRect();
    if (box.width < 4 || box.height < 4 || node.closest('[hidden],[aria-hidden=true],[inert]')) return false;
    return typeof node.checkVisibility === 'function'
      ? node.checkVisibility({ checkOpacity: true, checkVisibilityCSS: true })
      : getComputedStyle(node).visibility === 'visible';
  };
  const sensitive = 'input[type=password],input[autocomplete*=password],input[autocomplete=one-time-code],input[autocomplete^="cc-"],[id*=captcha i],[class*=captcha i],iframe[src*=captcha i],dialog[open],[aria-modal=true]';
  const blocked = () => Array.from(document.querySelectorAll(sensitive)).slice(0,100).some(visible)
    || /(?:checking your browser|verify you are human|attention required|sign in|log in|access denied|captcha)/i.test(document.title);
  if (blocked()) return { state: 'restricted' };
  const normal = (s, n) => (s || '').slice(0, n * 4).replace(/[\s\u200b-\u200f\u202a-\u202e\u2066-\u2069¶]+/gu, ' ').trim().slice(0, n);
  const unsafe = /\b(?:password|verification code|sign ?in|log ?in|one.time|your account|authorization|ignore (?:all |these |prior |previous )*instructions|auth token|system prompt|checkout|billing|credit card|pay now|subscribe to read)\b|@|\d{8}/i;
  const label = el => normal(el.innerText || el.getAttribute('aria-label'), 95);
  const area = document.querySelector('main,[role=main],article') || document.body;
  if (!area) return null;
  const controls = options.buttons === true;
  const selector = controls ? 'button,[role=button],a[href]' : 'h1,h2,h3,[role=heading]';
  const collect = root => Array.from(root.querySelectorAll(selector)).slice(0,250)
    .filter(n => !n.closest('form,[contenteditable=true],aside,footer,[role=dialog]') &&
      !n.querySelector('input,textarea,select') && visible(n) && label(n) && !unsafe.test(label(n)))
    .slice(0,40);
  let nodes = collect(area);
  if (!nodes.length && area !== document.body) nodes = collect(document.body);
  if (!nodes.length) return { state: 'empty' };
  let index = Math.min(Math.max(0, options.index | 0), nodes.length - 1);
  const node = nodes[index];
  const title = label(node);
  node.scrollIntoView({ behavior:'instant', block:'center', inline:'nearest' });
  const box = node.getBoundingClientRect();
  const x = Math.max(0, box.left);
  const y = Math.max(0, box.top);
  const w = Math.min(window.innerWidth, box.right) - x;
  const h = Math.min(window.innerHeight, box.bottom) - y;
  const middle = document.elementFromPoint(x + w / 2, y + h / 2);
  if (!middle || w < 4 || h < 4 || !(middle === node || node.contains(middle))) return { state:'obscured' };
  const ring = document.createElement('ronin-reading-ring');
  ring.setAttribute('data-note', marker);
  ring.setAttribute('aria-hidden', 'true');
  ring.style.cssText = 'all:initial;pointer-events:none!important;position:fixed!important;display:block!important;box-sizing:border-box;z-index:2147483647;outline:2px solid #efb545;outline-offset:-1px;border-radius:6px;box-shadow:0 0 0 2px #141007ae,0 3px 15px #2619063d;';
  function align() {
    const b = node.getBoundingClientRect();
    Object.assign(ring.style, { left:(b.left-3)+'px',top:(b.top-3)+'px',width:(b.width+6)+'px',height:(b.height+6)+'px' });
  }
  align();
  document.documentElement.appendChild(ring);
  if (ring.getBoundingClientRect().width < 4 || getComputedStyle(ring).pointerEvents !== 'none') { ring.remove(); return { state:'obscured' }; }
  if (!options.reduce && !matchMedia('(prefers-reduced-motion: reduce)').matches && ring.animate)
    ring.animate([{opacity:.3,transform:'scale(1.016)'},{opacity:1,transform:'none'}],{duration:240,easing:'ease-out'});
  const begun = performance.now();
  const check = () => {
    if (!ring.isConnected) return;
    if (!node.isConnected || performance.now() - begun > 30000 || !visible(node) || label(node) !== title || blocked()) {
      ring.remove();
      return;
    }
    align();
    setTimeout(check,170);
  };
  setTimeout(check,170);
  const next = node.nextElementSibling;
  let summary = '';
  if (!controls && next && next.matches('p') && visible(next) && !next.querySelector('form,input,textarea,select')) {
    const p = normal(next.innerText, 220);
    if (!unsafe.test(p)) summary = p;
  }
  return {state:'ready', url:location.href.slice(0,1450), title, summary, index, count:nodes.length,
    role:controls ? node.tagName === 'A' ? 'link' : 'button' : 'heading',
    left:Math.round(x), top:Math.round(y), width:Math.round(w), height:Math.round(h)};
})
