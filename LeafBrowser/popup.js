'use strict';
const $=id=>document.getElementById(id);
const names={auto:'自动识别',chrome:'Google Chrome',msedge:'Microsoft Edge',brave:'Brave',vivaldi:'Vivaldi',opera:'Opera'};
const copy={
  unpaired:['未配对','连接桌面端','在时叶桌面端开启浏览器统计，复制独立配对码并在下方输入。'],
  connecting:['连接中','正在连接时叶','正在与本机桌面端建立连接。'],
  online:['已连接','域名统计已启用','活动标签切换时同步状态，时长由桌面端计算。'],
  rejected:['需重新配对','配对码未通过验证','请确认桌面端的配对码是否已更新，重新输入后保存。'],
  offline:['等待重连','未连接到桌面端','请确认本机时叶已运行并开启浏览器统计。助手将自动重试。'],
  storage:['保存异常','未能保存配置','检查浏览器是否允许扩展使用本地存储，然后重试。']
};
let mode='auto', busy=false, dirty=false, paired=false, detected='chrome';
const buttons=Object.entries(names).map(([key,name])=>{
  const b=document.createElement('button'); b.type='button'; b.role='option'; b.textContent=name; b.dataset.mode=key;
  b.addEventListener('click',()=>{mode=key;dirty=true;reflect();closeList(true);});
  $('options').append(b);return b;
});
function reflect(){
  buttons[0].textContent=`自动识别 · ${names[detected]}`;
  for(const b of buttons){const active=b.dataset.mode===mode;b.setAttribute('aria-selected',active);if(active)$('choice').querySelector('span').textContent=b.textContent;}
}
function closeList(focus=false){$('choice').setAttribute('aria-expanded','false');$('options').hidden=true;if(focus)$('choice').focus();}
$('choice').onclick=()=>{
  if(!$('options').hidden){closeList();return;}
  $('options').hidden=false;$('choice').setAttribute('aria-expanded','true');buttons.find(b=>b.dataset.mode===mode).focus();
};
$('picker').addEventListener('keydown',e=>{
  if(e.key==='Escape'&&!$('options').hidden){e.preventDefault();closeList(true);}
  else if(['ArrowUp','ArrowDown'].includes(e.key)){
    e.preventDefault();if($('options').hidden){$('choice').click();return;}
    const delta=e.key==='ArrowUp'?-1:1;buttons[(buttons.indexOf(document.activeElement)+buttons.length+delta)%buttons.length].focus();
  }
});
document.addEventListener('pointerdown',e=>{if(!$('picker').contains(e.target))closeList();});
$('picker').addEventListener('focusout',e=>{if(!$('picker').contains(e.relatedTarget))closeList();});
function render(status){
  const [badge,heading,text]=copy[status.state]||copy.storage;
  $('badge').textContent=badge;$('badge').dataset.state=status.state;
  $('heading').textContent=heading;$('status').textContent=text+(status.state==='online'&&status.lastSuccess?' 上次同步 '+new Date(status.lastSuccess).toLocaleTimeString('zh-CN',{hour12:false}):'');
  paired=status.paired;detected=status.detected||'chrome';if(!dirty)mode=status.mode||'auto';reflect();
  $('forget').hidden=!paired;$('retry').hidden=!paired||status.state==='online';
  $('code').placeholder=paired?'已保存 · 留空则不更改':'粘贴时叶生成的配对码';
  $('save').textContent=paired?'保存设置':'配对并启用';
}
function error(message){$('error').textContent=message;$('error').hidden=!message;}
async function request(action){
  if(busy)return;
  busy=true;
  if(action!=='status'){
    error('');$('save').disabled=$('forget').disabled=$('retry').disabled=$('choice').disabled=true;
    $('save').textContent='正在更新…';
  }
  try{
    const msg={action};
    if(action==='pair'){msg.mode=mode;msg.code=$('code').value.trim();}
    const result=await chrome.runtime.sendMessage(msg);
    if(result.error){error(result.error==='input'?'请输入桌面端生成的完整配对码（43 个字符）。':'保存失败，请检查扩展存储权限。');return;}
    if(['pair','forget'].includes(action)){dirty=false;$('code').value='';}
    render(result);
  }catch{error('无法联系扩展后台，请重新打开弹窗。');}
  finally{
    busy=false;$('save').disabled=$('forget').disabled=$('retry').disabled=$('choice').disabled=false;
    $('save').textContent=paired?'保存设置':'配对并启用';
  }
}
$('form').onsubmit=e=>{e.preventDefault();request('pair');};
$('forget').onclick=()=>request('forget');$('retry').onclick=()=>request('refresh');
request('status');setInterval(()=>{if(!busy&&!document.hidden&&$('options').hidden&&document.activeElement!==$('code'))request('status');},4000);
