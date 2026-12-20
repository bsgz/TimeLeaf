'use strict';
const API = 'http://127.0.0.1:47831/v1/browser';
const PULSE = 'timeleaf-resume';
const TYPES = ['chrome', 'msedge', 'brave', 'vivaldi', 'opera'];
const HEARTBEAT = 15000;
const local = chrome.storage.local;
let config, detected, clock, retry, lastAttempt = 0, failures = 0;
let state = 'unpaired', lastSuccess = 0, lastReport = null;
let chain = Promise.resolve();

// One writer owns config, sequence numbers and requests. Wakeups cannot race edits.
function enqueue(task) {
  const result = chain.then(async () => {
    if (!config) await initialize();
    return task();
  });
  chain = result.catch(() => { state = 'storage'; });
  return result;
}

function codeOf(value) {
  if (typeof value !== 'string') return '';
  const token = value.trim();
  // A 32-byte base64url encoding has two unused low bits in the final digit.
  return /^[\w-]{42}[AEIMQUYcgkosw048]=?$/.test(token) ? token.replace(/=$/, '') : '';
}

async function detect() {
  const ua = navigator.userAgent + ' ' + (navigator.userAgentData?.brands || []).map(b => b.brand).join(' ');
  if (/Edg(?:e|A|iOS)?\/|Microsoft Edge/i.test(ua)) return 'msedge';
  if (/OPR\/|Opera/i.test(ua)) return 'opera';
  if (/Vivaldi/i.test(ua)) return 'vivaldi';
  if (/Brave/i.test(ua)) return 'brave';
  try { if (await navigator.brave?.isBrave()) return 'brave'; } catch { /* manual selection remains available */ }
  return 'chrome';
}

async function initialize() {
  await local.setAccessLevel({ accessLevel: 'TRUSTED_CONTEXTS' });
  const { pairing: p } = await local.get('pairing');
  detected = await detect();
  const candidate = {
    token: codeOf(p?.token),
    mode: TYPES.includes(p?.mode) ? p.mode : 'auto',
    client: typeof p?.client === 'string' && /^[a-zA-Z0-9-]{1,64}$/.test(p.client) ? p.client : crypto.randomUUID(),
    seq: Number.isSafeInteger(p?.seq) && p.seq >= 0 ? p.seq : 0
  };
  if (candidate.token) {
    state = 'connecting';
    await startTiming();
  } else {
    await chrome.alarms.clear(PULSE);
  }
  config = candidate;
}

async function startTiming() {
  const alarm = await chrome.alarms.get(PULSE);
  if (!alarm || alarm.periodInMinutes !== 0.5) await chrome.alarms.create(PULSE, {periodInMinutes: 0.5});
  if (!clock) clock = setInterval(() => schedule(false, true), HEARTBEAT);
}

function browser() { return config.mode === 'auto' ? detected : config.mode; }
function summary() {
  // No credentials, URLs, host names or profile ids go to the UI.
  return {paired: !!config.token, mode: config.mode, detected, state, lastSuccess};
}

async function focusedHost() {
  try {
    const w = await chrome.windows.getLastFocused({populate:false});
    if (!w.focused || w.incognito || w.state === 'minimized' || !['normal','popup'].includes(w.type)) return '';
    const [tab] = await chrome.tabs.query({active:true, windowId:w.id});
    if (!tab || tab.incognito || !tab.active || tab.windowId !== w.id || !tab.url) return '';
    const url = new URL(tab.url);
    if (url.protocol !== 'http:' && url.protocol !== 'https:') return '';
    const host = url.hostname.toLowerCase().replace(/\.$/, '');
    const labels = host.split('.');
    if (host.length > 253 || labels.length < 2 || labels.at(-1) === 'localhost' || !/[a-z]/.test(labels.at(-1)) ||
        !labels.every(s => /^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$/.test(s))) return '';
    const check = await chrome.windows.getLastFocused({populate:false});
    return check.id === w.id && check.focused && !check.incognito && check.state !== 'minimized' ? host : '';
  } catch { return ''; } // disappearing tabs/windows end the last segment
}

async function send(host, force=false) {
  if (!config.token) return;
  const name = browser();
  if (!force && lastReport?.host === host && lastReport.browser === name && state === 'online') return;
  clearTimeout(retry);
  if (config.seq >= Number.MAX_SAFE_INTEGER) { config.client = crypto.randomUUID(); config.seq = 0; }
  const body = {browser:name, host, client:config.client, seq:++config.seq};
  // Persist BEFORE sending, including failed requests. Never replay a stale host.
  await local.set({pairing:config});
  lastAttempt = Date.now();
  const controller = new AbortController();
  const timeout = setTimeout(() => controller.abort(), 2300);
  try {
    const response = await fetch(API, {
      method:'POST', headers:{Authorization:`Bearer ${config.token}`, 'Content-Type':'application/json'},
      credentials:'omit', redirect:'error', cache:'no-store', referrerPolicy:'no-referrer',
      body:JSON.stringify(body), signal:controller.signal
    });
    if (response.status === 200) {
      state='online'; failures=0; lastSuccess=Date.now(); lastReport={browser:name,host};
      return;
    }
    if (response.status === 409) {
      // A restored browser backup can contain an old counter. Retire that identity.
      config.client=crypto.randomUUID(); config.seq=0; state='offline';
    } else if ([401,403].includes(response.status)) { state='rejected'; return; }
    else state='offline';
  } catch { state='offline'; }
  finally { clearTimeout(timeout); }
  retry=setTimeout(() => schedule(false,true), Math.min(15000, 2000 * 2 ** Math.min(failures++,3)));
}

let normalQueued=false;
function schedule(blur=false,force=false) {
  // A later focus gain must not be swallowed by a normal update queued before blur.
  if (blur) normalQueued=false;
  if (!blur && !force && normalQueued) return;
  if (!blur && !force) normalQueued=true;
  enqueue(async () => {
    if(!blur && !force) normalQueued=false;
    if(!config.token) return;
    await send(blur ? '' : await focusedHost(), force);
  }).catch(() => {normalQueued=false;});
}

async function configure(message) {
  if(message.action==='status') return summary();
  if(message.action==='refresh') {
    if(config.token) await send(await focusedHost(),true);
    return summary();
  }
  if(message.action==='forget') {
    clearInterval(clock); clock=undefined;clearTimeout(retry);
    try { if(config.token) await send('',true); }
    finally {
      clearTimeout(retry);await local.remove('pairing');
      config={token:'', mode:'auto', client:crypto.randomUUID(),seq:0};
      state='unpaired'; lastSuccess=0; lastReport=null; failures=0;
      await chrome.alarms.clear(PULSE);
    }
    return summary();
  }
  if(message.action!=='pair' || !['auto',...TYPES].includes(message.mode)) return {error:'input'};
  const token=message.code === '' ? config.token : codeOf(message.code);
  if(!token) return {error:'input'};
  if(config.token && (config.token!==token || config.mode!==message.mode)) await send('',true);
  const next={...config,token,mode:message.mode};
  await local.set({pairing:next});config=next;
  state='connecting'; lastSuccess=0; failures=0; lastReport=null;
  await startTiming();await send(await focusedHost(),true);
  return summary();
}

chrome.runtime.onMessage.addListener((msg,sender,respond) => {
  if(sender.id!==chrome.runtime.id || sender.url!==chrome.runtime.getURL('popup.html') || !msg) return false;
  enqueue(()=>configure(msg)).then(respond,()=>respond({error:'storage'}));
  return true;
});
chrome.windows.onFocusChanged.addListener(id=>schedule(id===chrome.windows.WINDOW_ID_NONE));
chrome.windows.onRemoved.addListener(()=>schedule());
chrome.tabs.onActivated.addListener(()=>schedule());
chrome.tabs.onUpdated.addListener((_,change,tab)=>{
  if(tab.active && !tab.incognito && ('url' in change || change.status==='complete')) schedule();
});
chrome.tabs.onReplaced.addListener(()=>schedule());
chrome.tabs.onRemoved.addListener(()=>schedule());
chrome.alarms.onAlarm.addListener(alarm=>{
  if(alarm.name===PULSE && Math.abs(Date.now()-lastAttempt)>11000) schedule(false,true);
});
chrome.runtime.onStartup.addListener(()=>schedule());
chrome.runtime.onInstalled.addListener(()=>schedule());
// Runs on every worker hydration, not just browser launch. No sampling before opt-in.
schedule();
