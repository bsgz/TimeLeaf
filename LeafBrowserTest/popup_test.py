from pathlib import Path
from tempfile import TemporaryDirectory
from subprocess import run,PIPE
import os
base=Path(__file__).resolve().parent
src=base.parent/'LeafBrowser'
edge=Path(os.environ['ProgramFiles(x86)'])/'Microsoft/Edge/Application/msedge.exe'
with TemporaryDirectory(dir=base) as tmp:
    work=Path(tmp)
    html=(src/'popup.html').read_text('utf8').replace('<head>',f'<head><base href="{src.as_uri()}/"><script>window.chrome=window.chrome||{{}};chrome.runtime={{sendMessage:async msg=>({{paired:msg.action==="pair",detected:"msedge",mode:msg.mode||"auto",state:msg.action==="pair"?"online":"unpaired"}})}};</script>')
    html=html.replace('</body>', '''<output id="proof"></output><script>
    window.addEventListener('load',async()=>{
        const proof=document.getElementById('proof');
        try{
          if(document.querySelector('#badge').textContent!=='未配对')throw Error('status');
          document.querySelector('#choice').click();
          const choices=document.querySelectorAll('#options button');
          if(choices.length!==6 || document.querySelector('#options').hidden)throw Error('list');
          choices[2].click();
          document.querySelector('#code').value='A'.repeat(43);
          document.querySelector('#save').click();await new Promise(res=>setTimeout(res,30));
          if(document.querySelector('#code').value||document.querySelector('#badge').textContent!=='已连接'||document.querySelector('#forget').hidden)throw Error('pair');
          document.querySelector('#forget').click();await new Promise(res=>setTimeout(res,30));
          if(!document.querySelector('#forget').hidden||document.body.scrollWidth>384||document.body.offsetHeight>600)throw Error('layout');
          proof.textContent='PASS popup '+document.body.offsetWidth+'x'+document.body.offsetHeight;
        }catch(e){proof.textContent='FAIL '+e.message;}
    });</script></body>''')
    page=work/'preview.html';page.write_text(html,encoding='utf8');
    args=[str(edge),'--headless=new','--no-first-run','--no-default-browser-check','--disable-background-networking','--disable-sync','--disable-extensions','--user-data-dir='+str(work/'profile'),'--virtual-time-budget=1000','--dump-dom',page.as_uri()]
    result=run(args,stdout=PIPE,stderr=PIPE,timeout=30);out=result.stdout.decode('utf8',errors='replace');proof=out.partition('<output id="proof">')[2].partition('</output>')[0];print(proof or result.stderr.decode('utf8','replace')[-400:]);assert proof.startswith('PASS popup')
