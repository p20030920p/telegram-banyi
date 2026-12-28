// Runs only in the top document of WebK, WebA or the app's in-memory sample.
// No fetch, clipboard, storage, API keys, Telegram APIs or access to login / compose fields.
(config => {
  'use strict';
  const official = location.origin === 'https://web.telegram.org' && /^\/[ka](?:\/|$)/.test(location.pathname);
  if (window !== window.top || !(config.sample ? location.href === 'https://sample.banyi.invalid/' : official)) return false;
  if (!window.chrome?.webview) return false;
  const unique = Symbol.for('banyi.reader');
  window[unique]?.dispose?.();
  const channel = window.chrome.webview;
  const own = '[data-banyi-line]';
  const base = '.bubble[data-mid],.Message[data-message-id],[data-testid="message"][data-message-id]';
  const candidate = [
    '.bubbles .bubble[data-mid] .bubble-content > .message',
    '.bubbles .bubble[data-mid] .document-wrapper > .document-message',
    '.Message[data-message-id] .text-content',
    '[data-testid="message"][data-message-id] .text-content'
  ].join(',');
  const excluded = [
    own, '.time', 'time', '.MessageMeta', '.message-meta', '.message-time', '.message-status',
    '.Reactions', '.ReactionsList', '.reaction', '.reactions', '.reactions-like-block', 'reactions-element',
    '.webpage', '.WebPage', '.link-preview', '.reply', '.reply-content', '.reply-markup', '.MessageReply',
    '.reply-message', '.reply-header', '.quote-reply', '.name', '.peer-title', '.sender-title', '.message-title',
    '.document-wrapper', '.document', '.attachment', '.audio', '.media-container', '.inline-keyboard',
    '.monospace-text', '.code-header', 'pre', 'code', 'kbd', 'samp', 'script', 'style',
    '.spoiler', '.spoiler-text', '.message-spoiler-overlay', '.Spoiler', '.text-entity-spoiler',
    '.spoiler-content', '[data-entity-type="spoiler"]', '.message-summary', 'svg', 'canvas', 'video',
    'textarea', 'input', '[contenteditable]', 'button', '[role="button"]', '[hidden]', '[aria-hidden="true"]'
  ].join(',');
  const skipBubble = '.service,.is-date,.is-sponsored,.is-service,.is-placeholder,.emoji-big,.sticker,.is-sticker,.MessageService';
  const footer = '.time, .clearfix, reactions-element, .reactions, .Reactions, .MessageMeta, .message-meta, .message-time, .ReactionsList, .webpage';
  const skipArea = '[contenteditable],.bubbles-remover,.reply,.reply-markup,.composer,.input-message-container,.MessageReply,.message-input-wrapper,[aria-hidden="true"],[hidden]';
  const scrollers = '.bubbles-scrollable,.MessageList,.messages-layout,.scrollable-y';
  const cache = new Map(), active = new Map(), rendered = new Map(), failed = new Map();
  let firstVisible = new WeakMap();
  let route=config.route, cloud=!!config.cloud, paused=!!config.paused;
  const callbacks = new AbortController();
  let enabled = !!config.enabled, large = !!config.large, stopped = false;
  let counter = 0, tick = 0, lastStatus = '', cacheLength = 0;
  const send = packet => {
    if (!stopped) channel.postMessage({ session:config.session, route, ...packet });
  };
  const tidy = s => s.replace(/[\u200b\u200e\u200f\u202a-\u202e\u2066-\u2069\ufeff]/gu, '')
    .replace(/\u00a0/g, ' ').replace(/[ \t]+\n/g, '\n').replace(/\n{3,}/g, '\n\n').trim();

  function body(node) {
    let result = '';
    const newline = () => { if (result && !result.endsWith('\n')) result += '\n'; };
    function visit(n) {
      if (n.nodeType === 3) { result += n.data; return; }
      if (n.nodeType !== 1 || n.matches(excluded)) return;
      if (n.tagName === 'BR') { result += '\n'; return; }
      if (n.tagName === 'IMG') {
        if (n.matches('.emoji, .emoji-image, [data-emoji]') && n.alt) result += n.alt;
        return;
      }
      if (n.style.display === 'none' || n.style.visibility === 'hidden') return;
      const block = /^(?:P|DIV|LI|H[1-6]|BLOCKQUOTE|TR)$/.test(n.tagName);
      if (block) newline();
      for (const c of n.childNodes) visit(c);
      if (block) newline();
    }
    for (const child of node.childNodes) visit(child);
    return tidy(result);
  }
  function needsTranslation(source) {
    const s = source.replace(/(?:https?:\/\/|www\.|(?:t|telegram)\.me\/)[^\s]+/giu,' ')
      .replace(/[\w.+-]+@[\w.-]+\.\w+|@[a-zA-Z0-9_]+|(?:^|\s)\/[a-zA-Z0-9_]+|0x[\da-f]{8,}/gi,' ')
      .replace(/(?:\b[a-z0-9-]+\.)+(?:com|net|org|io|me|cn|app|dev)(?:\/[^\s]*)?/gi,' ');
    if (!s || !/\p{Letter}/u.test(s)) return false;
    if (/[\p{Script=Hiragana}\p{Script=Katakana}\p{Script=Hangul}]/u.test(s)) return true;
    const han = s.match(/\p{Script=Han}/gu)?.length || 0;
    const other = s.replace(/\p{Script=Han}/gu,'');
    const count = other.match(/\p{Letter}/gu)?.length || 0;
    if (!count) return false;
    if (han && !/[^\p{Script=Latin}\p{N}\p{P}\p{S}\p{M}\s]/u.test(other)) {
      const words = other.match(/\p{Script=Latin}{2,}/gu) || [];
      return words.length >= 2 && count >= 5 && count >= han/2;
    }
    return !han || count >= 2;
  }

  function remember(src, translation) {
    if (cache.has(src)) return;
    cache.set(src, translation);
    cacheLength += src.length + translation.length;
    while (cache.size > 480 || cacheLength > 560000) {
      const [first, value] = cache.entries().next().value;
      cache.delete(first);
      cacheLength -= first.length + value.length;
    }
  }

  // The model may localize a time zone, omit it or rewrite an address. Compare
  // exact source tokens and flag the original instead of guessing a conversion.
  function detailNote(src, translated) {
    const notes=[];
    const bare=src.replace(/(?:https?:\/\/|www\.)\S+/gi,' ');
    const zones=bare.match(/\b(?:UTC|GMT)(?:\s?[+\-−]\d{1,2}(?::?\d{2})?)?\b|\b(?:[ECPM][SD]T|CET|CEST|EET|EEST|JST|KST|IST|MSK|HKT|AEST|AEDT)\b/g)||[];
    const lost=Array.from(new Set(zones)).filter(z=>!translated.includes(z));
    if(lost.length) notes.push('原文时区 '+lost.slice(0,3).join(' / '));
    const urls=(src.match(/https?:\/\/[^\s<>"，。！？、；）】]+/giu)||[]).map(u=>u.replace(/[.,;:!?)\]]+$/,''));
    const addresses=bare.match(/[\w.+-]+@[\w.-]+\.\w+|@[a-zA-Z0-9_]{3,}/g)||[];
    if (urls.some(u=>!translated.includes(u)) || addresses.some(a=>!translated.includes(a)))
      notes.push('链接和账号请核对原文');
    return notes.join(' · ');
  }

  // Anchor the first visible bubble when reading history. Stay pinned only if already at the bottom.
  function savePlace(box) {
    const limit = box.getBoundingClientRect(), reverse = getComputedStyle(box).flexDirection === 'column-reverse';
    const end = reverse ? Math.abs(box.scrollTop) : (box.scrollHeight-box.scrollTop-box.clientHeight);
    if (end < 18) return () => { box.scrollTop = reverse ? 0 : box.scrollHeight; };
    for (const item of box.querySelectorAll(base)) {
      const r = item.getBoundingClientRect();
      if (r.height && r.bottom > limit.top+2 && r.top < limit.bottom && !item.closest('.bubbles-remover')) {
        return () => {
          if (item.isConnected) {
            const diff = item.getBoundingClientRect().top-r.top;
            if (Math.abs(diff)>0.5) box.scrollTop += diff;
          }
        };
      }
    }
    return () => {};
  }
  function commit(changes) {
    if (!changes.length) return;
    const boxes = new Set();
    for (const c of changes) {
      const box = c.el.closest(scrollers);
      if (box && box.clientHeight) boxes.add(box);
    }
    const restore = Array.from(boxes, savePlace);
    for (const c of changes) c.edit();
    for (const fn of restore) fn();
  }
  function clearLines() {
    const edits = [];
    for (const [el, entry] of rendered) edits.push({el,edit:()=>entry.host.remove()});
    commit(edits); rendered.clear();
  }

  // A shadow tree keeps the translated text out of Telegram's original textContent.
  // Never interpret model output as markup or a clickable link.
  function makeLine(el, src, val, error) {
    const host = document.createElement('span');
    host.setAttribute('data-banyi-line', error ? 'retry' : 'ok');
    host.setAttribute('lang','zh-Hans');
    host.dir = 'ltr';
    const root = host.attachShadow({mode:config.sampleTest?'open':'closed'});
    const css = new CSSStyleSheet();
    css.replaceSync([
      ':host{display:contents;color:inherit;white-space:pre-wrap;font:inherit}',
      '.rule{display:block;height:1px;clear:both;margin:6px 0 5px;background:currentColor;opacity:.14;pointer-events:none}',
      '.line{font-family:"Microsoft YaHei UI","Microsoft YaHei",sans-serif;font-size:1em;line-height:1.55;',
      'font-weight:400;letter-spacing:.01em;overflow-wrap:anywhere;white-space:pre-wrap;unicode-bidi:isolate;',
      'direction:ltr;color:inherit;text-align:start}',
      '.line.big{font-size:1.14em}',
      '.note{display:inline-block;font:12px/1.55 "Microsoft YaHei UI",sans-serif;margin:2px 4px 1px 5px;padding:0 5px;',
      'color:inherit;background:color-mix(in srgb,currentColor 8%,transparent);border-radius:4px;user-select:none}',
      '.tag{display:inline-block;font-size:11px;line-height:16px;height:16px;padding:0 3px;margin:0 6px 0 0;',
      'border-radius:4px;user-select:none;vertical-align:1px;font-weight:600;',
      'background:color-mix(in srgb,currentColor 10%,transparent);color:var(--message-primary-color,var(--color-primary,#168477))}',
      'button{font:inherit;font-size:12px;color:inherit;opacity:.8;background:none;border:none;padding:0;cursor:pointer;text-decoration:underline}'
    ].join(''));
    root.adoptedStyleSheets = [css];
    const rule=document.createElement('span'), line=document.createElement('span'), tag=document.createElement('span');
    rule.className='rule';
    line.className=large?'line big':'line'; line.dir='ltr';
    tag.className='tag'; tag.textContent='译'; tag.setAttribute('aria-hidden','true');
    line.append(tag);
    if (error) {
      const again=document.createElement('button');
      again.type='button'; again.textContent=(failed.get(src)||'未能翻译')+' · 重试';
      if(cloud) again.title='重试将使用 DeepSeek，可能产生费用';
      again.addEventListener('click', ev => {
        ev.preventDefault(); ev.stopPropagation(); failed.delete(src); send({type:'retry'}); schedule(0);
      });
      line.append(again);
    } else {
      line.append(document.createTextNode(val));
      const note=detailNote(src,val);
      if(note){
        const hint=document.createElement('span');
        hint.className='note'; hint.textContent=note; line.append(hint);
      }
    }
    root.append(rule,line);
    let before=Array.from(el.children).find(x=>x.matches(footer) && !x.matches(own));
    // Inverted link previews may come before the actual caption.
    if (before?.matches('.webpage') && before === el.firstElementChild && !before.previousSibling) {
      before=Array.from(el.children).find(x=>x.matches(footer) && !x.matches('.webpage'));
    }
    el.insertBefore(host,before||null);
    rendered.set(el,{src,host,line,error});
  }

  function schedule(ms = 65) {
    if (stopped || !enabled || paused || tick) return;
    tick = setTimeout(()=>{ tick=0; scan(); },ms);
  }
  function status(seen, waiting, failures) {
    const key = [seen,waiting,failures].join('/');
    if (key !== lastStatus) { lastStatus=key; send({type:'state',seen,waiting,failures}); }
  }
  function visibleAncestors(el) {
    for (let node=el; node; node=node.parentElement) {
      const style=getComputedStyle(node);
      if (style.visibility!=='visible' || style.display==='none' || Number(style.opacity)===0) return false;
    }
    return true;
  }
  function scan() {
    if (!enabled || stopped || paused) return;
    if (cloud && document.hidden && !config.sampleTest) return;
    const candidates=[], present=new Set(), wanted=new Set(), changes=[];
    const h=innerHeight, w=innerWidth;
    let seen=0,failures=0;
    for (const el of document.querySelectorAll(candidate)) {
      const bubble=el.closest(base);
      if (!bubble || bubble.matches(skipBubble) || el.closest(skipArea)) continue;
      const r=el.getBoundingClientRect();
      if (!r.width || !r.height || r.left>=w || r.right<=0) continue;
      present.add(el);
      const clip = cloud ? el.closest(scrollers)?.getBoundingClientRect() : null;
      const visible=r.bottom>Math.max(0,clip?.top??0) && r.top<Math.min(h,clip?.bottom??h)
        && (!cloud || (r.left<Math.min(w,clip?.right??w) && r.right>Math.max(0,clip?.left??0)
          && (el.checkVisibility ? el.checkVisibility({opacityProperty:true,visibilityProperty:true})
            : visibleAncestors(el))));
      const near = cloud ? visible : r.bottom >= -h*0.9 && r.top <= h*1.65;
      if (!near) firstVisible.delete(el);
      const prev = rendered.get(el);
      if (!near && !prev) continue;
      const src = body(el);
      if (prev && (prev.src!==src || prev.host.parentElement!==el || prev.error!==failed.has(src))) {
        changes.push({el,edit:()=>prev.host.remove()});
        rendered.delete(el);
      }
      if (!near || !src || src.length>65536 || !needsTranslation(src)) continue;
      if (cloud) {
        if (bubble.dataset.peerId==='777000' || /(?:^|[#/])777000(?:$|[/?&])/.test(location.hash)
            || /\bsk-[a-z0-9_-]{14,}\b|-----BEGIN [A-Z ]*PRIVATE KEY-----/i.test(src)
            || (/\d{3,}/.test(src) && /login code|verification code|one[- ]time (password|code)|security code|код (для )?входа|验证码|登入碼|登录码|認証コード|인증번호/i.test(src))) continue;
        // Do not bill a quickly passing bubble while scrolling through history.
        let observed=firstVisible.get(el);
        if(!observed || observed.src!==src || observed.route!==route) {
          observed={src,route,since:performance.now()}; firstVisible.set(el,observed);
        }
        if(performance.now()-observed.since<220 && !cache.has(src)) {schedule(230); continue;}
      }
      if (visible) seen++;
      if (rendered.has(el)) {
        const item=rendered.get(el);
        if (item.error && visible) failures++;
        if (item.line.classList.contains('big')!==large)
          changes.push({el,edit:()=>item.line.classList.toggle('big',large)});
        continue;
      }
      if (cache.has(src) || failed.has(src)) {
        const err=failed.has(src);
        if (visible && err) failures++;
        changes.push({el,edit:()=>makeLine(el,src,cache.get(src),err)});
      } else {
        // New arrivals and the visible screen take priority over older offscreen history.
        candidates.push({src, visible, distance:config.mobile && config.sample ? r.top : Math.abs(h-r.bottom)});
        wanted.add(src);
      }
    }
    for (const [el,item] of rendered) if (!present.has(el)) {
      if (item.host.isConnected) changes.push({el,edit:()=>item.host.remove()});
      else item.host.remove();
      rendered.delete(el);
    }
    commit(changes);
    for (const [id,job] of active) {
      if (!wanted.has(job.src)) {
        send({type:'cancel',id}); active.delete(id);
      } else if (performance.now()-job.started>180000) {
        send({type:'cancel',id}); active.delete(id); failed.set(job.src,'翻译超时'); schedule();
      }
    }
    candidates.sort((a,b)=>Number(b.visible)-Number(a.visible)||a.distance-b.distance);
    const running=new Set(Array.from(active.values(),v=>v.src));
    for (const c of candidates) {
      if (active.size>=(config.mobile?2:cloud?3:5)) break;
      if (running.has(c.src) || failed.has(c.src)) continue;
      const id=++counter;
      active.set(id,{src:c.src,started:performance.now()}); running.add(c.src);
      send({type:'translate',id,text:c.src});
    }
    status(seen,new Set(candidates.map(v=>v.src)).size,failures);
  }
  function pauseJobs() {
    clearTimeout(tick); tick=0;
    for (const id of active.keys()) send({type:'cancel',id});
    active.clear(); lastStatus='';
    firstVisible=new WeakMap();
  }
  function cancelAll() {
    pauseJobs(); failed.clear(); cache.clear(); cacheLength=0;
    clearLines();
  }
  function onPacket(event) {
    const m=event.data;
    if (m?.session!==config.session || stopped) return;
    if (m.type==='preferences') {
      if (route!==m.route || cloud!==!!m.cloud) {
        cancelAll(); route=m.route; cloud=!!m.cloud;
      }
      enabled=!!m.enabled; large=!!m.large; paused=(cloud || config.mobile) && !!m.paused;
      if (!enabled) { cancelAll(); status(0,0,0); }
      else if (paused) pauseJobs();
      else schedule(0);
    } else if (m.type==='retry') {
      failed.clear(); schedule(0);
    } else if (m.type==='result' && m.route===route && enabled && active.has(m.id)) {
      const {src}=active.get(m.id);
      active.delete(m.id);
      if (typeof m.value==='string' && m.value.trim()) remember(src,m.value.trim());
      else {
        failed.set(src,typeof m.error==='string'?m.error:'未能翻译');
        if (failed.size>200) failed.delete(failed.keys().next().value);
      }
      // Re-read the actual body before painting. Replaced, edited and recycled bubbles
      // can never receive a stale result, even when Telegram reuses the same data-mid.
      schedule(14);
    }
  }
  channel.addEventListener('message',onPacket);
  const observer = new MutationObserver(records=>{
    if (!enabled || tick) return;
    for (const r of records) {
      if (r.type==='characterData') {
        if (!r.target.parentElement?.closest(base)) continue;
      } else if (r.type==='childList' && [...r.addedNodes,...r.removedNodes].every(n=>n.nodeType===1 && n.matches(own))) continue;
      else if (r.type==='attributes' && r.attributeName==='class' &&
        !r.target.matches('.bubbles,.chat,.MessageList,.bubble,.Message,.text-content,.message,.spoiler-text,.spoiler')) continue;
      schedule(); break;
    }
  });
  observer.observe(document.documentElement,{childList:true,subtree:true,characterData:true,attributes:true,
    attributeFilter:['data-mid','data-peer-id','data-message-id','hidden','class','aria-hidden']});
  for (const name of ['scroll','resize','visibilitychange','hashchange','pageshow'])
    window.addEventListener(name,()=>schedule(45),{capture:true,passive:true,signal:callbacks.signal});
  const retryTimer=setInterval(()=>{if (enabled && !document.hidden) schedule(10);},2500);
  window[unique]={dispose() {
    observer.disconnect(); callbacks.abort(); clearInterval(retryTimer);
    channel.removeEventListener('message',onPacket); cancelAll(); stopped=true;
  }};
  if (enabled) schedule(0);
  return true;
})(__BANYI_CONFIG__)
