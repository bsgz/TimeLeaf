from pathlib import Path
import subprocess,json,sys
exe=Path(sys.argv[1]).resolve()
lines=[{'jsonrpc':'2.0','id':1,'method':'initialize','params':{'protocolVersion':'2025-06-18','clientInfo':{'name':'check','version':'1'},'capabilities':{}}},{'jsonrpc':'2.0','method':'notifications/initialized'},{'jsonrpc':'2.0','id':2,'method':'tools/list'},{'jsonrpc':'2.0','id':3,'method':'tools/call','params':{'name':'usage','arguments':{'from':'2001-01-02T09:00','to':'2001-01-02T10:00'}}}]
proc=subprocess.run([exe],input=''.join(json.dumps(m)+'\n' for m in lines),text=True,stdout=subprocess.PIPE,timeout=20,check=True)
a,b,c=[json.loads(line)['result'] for line in proc.stdout.splitlines()];assert a['protocolVersion']=='2025-06-18' and b['tools'][0]['name']=='usage' and not c['isError'];assert 'apps' in json.loads(c['content'][0]['text']);print('MCP initialize, tools/list, usage OK')