import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import vm from 'node:vm';
import {randomBytes} from 'node:crypto';
import {createServer} from 'node:http';
const src=readFileSync(new URL('../LeafBrowser/worker.js',import.meta.url),'utf8');
const manifest=JSON.parse(readFileSync(new URL('../LeafBrowser/manifest.json',import.meta.url)));
assert.equal(manifest.incognito,'not_allowed');assert.equal(manifest.manifest_version,3);assert.deepEqual(manifest.host_permissions,['http://127.0.0.1/*']);
for(const name of Object.values(manifest.icons))assert.equal(readFileSync(new URL('../LeafBrowser/'+name,import.meta.url))[1],80);
const token=randomBytes(32).toString('base64url');
const packets=[];
const server=createServer((req,res)=>{
  let s='';req.on('data',d=>s+=d);req.on('end',()=>{
    assert.equal(req.method,'POST');assert.equal(req.url,'/v1/browser');assert.equal(req.headers['content-type'],'application/json');assert.equal(req.headers.authorization,'Bearer '+token);
    assert.equal(req.headers.cookie,undefined);assert.equal(req.headers.referer,undefined);
    const body=JSON.parse(s);assert.deepEqual(Object.keys(body).sort(),['browser','client','host','seq']);
    assert.match(body.client,/^[a-zA-Z0-9-]{1,64}$/);assert.ok(Number.isSafeInteger(body.seq));packets.push(body);
    res.writeHead(200);res.end();
  });
});
await new Promise(r=>server.listen(0,'127.0.0.1',r));
const endpoint='http://127.0.0.1:'+server.address().port+'/v1/browser';
function context(store={},ua='Edg/133'){
  const ev=()=>({addListener(fn){this.fn=fn;},fire(...args){return this.fn(...args);}});
  let w={id:2,focused:true,state:'normal',type:'normal',incognito:false};
  let t={url:'https://www.Example.com:8443/private?omit=anything#abc',active:true,incognito:false,windowId:2};
  let timers=new Map(),n=0;const timer=(f,d)=>{timers.set(++n,{f,d});return n;};
  let calls=0,alarm,reads=0,status=200;
  const chrome={
    runtime:{id:'abc',getURL:path=>'chrome-extension://abc/'+path,onMessage:ev(),onStartup:ev(),onInstalled:ev()},
    storage:{local:{setAccessLevel:async obj=>assert.equal(obj.accessLevel,'TRUSTED_CONTEXTS'),get:async()=>structuredClone(store),set:async obj=>Object.assign(store,structuredClone(obj)),remove:async k=>delete store[k]}},
    alarms:{onAlarm:ev(),get:async()=>alarm,create:async(name,o)=>{alarm={name,...o};},clear:async()=>{alarm=null;}},
    windows:{getLastFocused:async()=>({...w}),onRemoved:ev(),onFocusChanged:ev(),WINDOW_ID_NONE:-1},
    tabs:{query:async q=>{assert.equal(q.active,true);reads++;return [new Proxy(t,{get:(obj,k)=>{assert.notEqual(k,'title');return obj[k];}})];},onActivated:ev(),onUpdated:ev(),onReplaced:ev(),onRemoved:ev()}
  };
  const sandbox=vm.createContext({chrome,navigator:{userAgent:ua},URL,AbortController,crypto:globalThis.crypto,clearTimeout:id=>timers.delete(id),clearInterval:id=>timers.delete(id),setInterval:timer,setTimeout:timer,
    fetch:async(url,opts)=>{calls++;assert.equal(url,'http://127.0.0.1:47831/v1/browser');assert.equal(opts.redirect,'error');assert.equal(opts.credentials,'omit');assert.equal(JSON.parse(opts.body).seq,store.pairing.seq);if(status===0)throw new Error('offline');if(status!==200)return {status};return fetch(endpoint,opts);}
  });
  vm.runInContext(src,sandbox);
  const msg=(action,extras={})=>new Promise(res=>chrome.runtime.onMessage.fire({action,...extras},{id:'abc',url:chrome.runtime.getURL('popup.html')},res));
  const flush=()=>msg('status');
  return {msg,flush,w,t,chrome,store,timers, get calls(){return calls;},get alarm(){return alarm;},get reads(){return reads;},set status(x){status=x;},async tick(d){const task=[...timers.values()].find(v=>v.d===d);assert.ok(task,'timer '+d);task.f();await flush();}};
}
try{
  let c=context();await c.flush();assert.equal(c.calls,0);assert.equal(c.reads,0);assert.equal((await c.msg('pair',{mode:'auto',code:'bad'})).error,'input');assert.equal(c.calls,0);
  const reply=await c.msg('pair',{mode:'auto',code:token});assert.equal(reply.state,'online');assert.ok(!JSON.stringify(reply).includes(token));assert.equal(packets.at(-1).browser,'msedge');assert.equal(packets.at(-1).host,'www.example.com');assert.equal(c.alarm.periodInMinutes,.5);
  assert.ok(!JSON.stringify(c.store).includes('example'));const client=packets.at(-1).client;
  await c.tick(15000);assert.equal(packets.at(-1).seq,2);
  c.w.focused=false;c.chrome.windows.onFocusChanged.fire(-1);await c.flush();assert.equal(packets.at(-1).host,'');
  c.t.url='http://xn--fsq.com/abc';c.w.focused=true;c.chrome.windows.onFocusChanged.fire(2);await c.flush();assert.equal(packets.at(-1).host,'xn--fsq.com');
  c.chrome.tabs.onActivated.fire();c.chrome.windows.onFocusChanged.fire(-1);c.chrome.windows.onFocusChanged.fire(2);await c.flush();assert.equal(packets.at(-2).host,'');assert.equal(packets.at(-1).host,'xn--fsq.com');
  c.t.incognito=true;c.chrome.tabs.onActivated.fire();await c.flush();assert.equal(packets.at(-1).host,'');
  c.t.incognito=false;c.w.incognito=true;const oldReads=c.reads;await c.tick(15000);assert.equal(c.reads,oldReads);assert.equal(packets.at(-1).host,'');
  c.w.incognito=false;
  for(const bad of ['chrome://settings','file:///a','about:blank','data:text/plain,hello','ftp://example.com','malformed','edge://history','http://localhost:3000','http://127.0.0.1','http://[::1]','http://printer','https://example.123','https://dev.localhost']){c.t.url=bad;await c.msg('refresh');assert.equal(packets.at(-1).host,'');}
  c.t.url='https://new.example/test';c.chrome.tabs.onUpdated.fire(7,{url:true},c.t);await c.flush();assert.equal(packets.at(-1).host,'new.example');
  c.w.state='minimized';await c.msg('refresh');assert.equal(packets.at(-1).host,'');
  const last=packets.at(-1).seq;
  c=context(c.store);await c.flush();assert.equal(packets.at(-1).client,client);assert.ok(packets.at(-1).seq>last);assert.equal(c.alarm.periodInMinutes,.5);
  c.status=0;assert.equal((await c.msg('refresh')).state,'offline');c.t.url='https://after.example/path';c.status=200;await c.tick(2000);assert.equal(packets.at(-1).host,'after.example');
  c.status=409;await c.msg('refresh');c.status=200;await c.tick(2000);assert.notEqual(packets.at(-1).client,client);
  c.status=401;assert.equal((await c.msg('refresh')).state,'rejected');c.status=200;
  const fresh=context({},'Chrome/123');await fresh.msg('pair',{mode:'auto',code:token});assert.notEqual(packets.at(-1).client,c.store.pairing.client);assert.equal(packets.at(-1).browser,'chrome');
  for(const mode of ['brave','vivaldi','opera','msedge','chrome']){await fresh.msg('pair',{mode,code:''});assert.equal(packets.at(-1).browser,mode);assert.equal(packets.at(-2).host,'');}
  await fresh.msg('forget');assert.ok(!fresh.store.pairing);assert.equal(fresh.alarm,null);assert.equal(packets.at(-1).host,'');assert.equal(fresh.timers.size,0);
  console.log(`PASS ${packets.length} synthetic loopback POSTs: opt-in, privacy, focus, alarms, hydration, counters, retries, conflict, profile isolation, browser selection, unpair`);
}finally{server.close();server.closeAllConnections();}
