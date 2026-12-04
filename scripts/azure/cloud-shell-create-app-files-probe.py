"""One approved regular-App seed PUT, no retry. Public journal only; synthetic signing key RAM only."""
import base64
import hashlib
import json
import os
import subprocess
import time
import urllib.request
import urllib.error
import uuid
from pathlib import Path
from cryptography.hazmat.primitives import serialization
from cryptography.hazmat.primitives.asymmetric import ec

SUB='395259d2-88e2-44e1-8d0e-4d0c4973fde7'
BASE='https://management.azure.com/subscriptions/'+SUB+'/resourceGroups/rg-uninet-student'
APP=BASE+'/providers/Microsoft.App/containerApps/uninet-dp-files-compat'
PROD=BASE+'/providers/Microsoft.App/containerApps/uninet-backend-api'
ENV=BASE+'/providers/Microsoft.App/managedEnvironments/uninet-env'
API='?api-version=2024-03-01'
IMAGE='docker.io/trangtanduoc/uninet-dp-rehearsal@sha256:0be54b8a28d15bf47beb5b8daaf80803babbb5aa73a086a5bd46f836028fd2b2'
OPTIONS='uid=1654,gid=1654,dir_mode=0700,file_mode=0600,vers=3.1.1,nosharesock,cache=strict,actimeo=1'
JOURNAL=Path.home()/'.uninet-app-files-compat-20261128'

def need(ok,code):
 if not ok:raise RuntimeError(code)
def persist(name,data):
 fd=os.open(JOURNAL/name,os.O_WRONLY|os.O_CREAT|os.O_EXCL,0o600)
 with os.fdopen(fd,'w') as f:json.dump(data,f,sort_keys=True);f.flush();os.fsync(f.fileno())
 fd=os.open(JOURNAL,os.O_RDONLY|os.O_DIRECTORY)
 try:os.fsync(fd)
 finally:os.close(fd)
def az(args):
 r=subprocess.run(['az']+args+['--only-show-errors','-o','json'],capture_output=True,text=True,timeout=40)
 need(r.returncode==0,'AZ_READ_FAILED');return json.loads(r.stdout)
class NoRedirect(urllib.request.HTTPRedirectHandler):
 def redirect_request(self,*a,**k):raise RuntimeError('REDIRECT_REJECTED')

stage='AUTH';write=False
try:
 need(not JOURNAL.exists(),'PRIOR_OPERATION_RECONCILE_ONLY')
 a=az(['account','show']);need(a['id']==SUB and a['state']=='Enabled','SUBSCRIPTION_MISMATCH')
 token=az(['account','get-access-token','--subscription',SUB,'--resource','https://management.azure.com/'])['accessToken']
 opener=urllib.request.build_opener(NoRedirect())
 def call(method,url,body=None,missing=False):
  need((method=='GET' and url.startswith(BASE+'/')) or (method=='PUT' and url==APP+API),'SCOPE_REJECTED')
  req=urllib.request.Request(url,method=method,data=json.dumps(body).encode() if body else None,headers={'Authorization':'Bearer '+token,'Content-Type':'application/json'})
  try:
   with opener.open(req,timeout=45) as r:
    raw=r.read(2000000);return r.status,(json.loads(raw) if raw.strip() else {})
  except urllib.error.HTTPError as e:
   raw=e.read(65536)
   try:code=json.loads(raw).get('error',{}).get('code')
   except ValueError:code=None
   if missing and e.code==404 and code=='ResourceNotFound':return 404,None
   safe=code if code in ('ContainerAppVolumeMountOptionsNotSupported','AuthorizationFailed','RequestDisallowedByPolicy','BadRequest','Conflict') else 'WITHHELD'
   raise RuntimeError('HTTP_'+str(e.code)+'_'+safe) from None
 stage='PREFLIGHT'
 _,existing=call('GET',APP+API,missing=True);need(existing is None,'TEST_APP_ALREADY_EXISTS')
 _,storage=call('GET',ENV+'/storages/uninet-dp-smb'+API)
 s=storage['properties']['azureFile'];need(s['accountName']=='stuninetdp395259d2' and s['shareName']=='github-keyring' and s['accessMode']=='ReadWrite','STORAGE_MISMATCH')
 _,environment=call('GET',ENV+API);need(environment['properties']['provisioningState']=='Succeeded','ENVIRONMENT_NOT_READY')
 _,prod=call('GET',PROD+API);p=prod['properties']
 need(p['latestRevisionName']==p['latestReadyRevisionName']=='uninet-backend-api--0000003','PRODUCTION_REVISION_DRIFT')
 _,rev=call('GET',PROD+'/revisions/uninet-backend-api--0000003'+API)
 need(rev['properties']['active'] and rev['properties']['healthState']=='Healthy','PRODUCTION_NOT_HEALTHY')
 flags={x['name']:x.get('value') for x in p['template']['containers'][0]['env']}
 need(all(flags.get(k)=='false' for k in ['BackgroundWorkers__Enabled','GitHubSync__Enabled','GitHubSync__ManualEnqueueEnabled','GitHubSync__ScopedManual__Enabled','GitHubApp__Enabled','GitHubApp__ValidateDeployment']),'FEATURE_FLAGS_DRIFT')
 _,deps=call('GET',BASE+'/providers/Microsoft.Resources/deployments?api-version=2022-09-01')
 need(not deps.get('nextLink') and all(x['properties']['provisioningState'] in ['Succeeded','Failed','Canceled'] for x in deps['value']),'COMPETING_DEPLOYMENTS')
 with opener.open('https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/health',timeout=20) as r:need(r.status==200,'HEALTH_FAILED')
 stable={'template':p['template'],'configuration':p['configuration'],'revision':p['latestReadyRevisionName']}
 run=uuid.uuid4().hex;challenge=os.urandom(32).hex();key=ec.generate_private_key(ec.SECP256R1())
 private=base64.b64encode(key.private_bytes(serialization.Encoding.DER,serialization.PrivateFormat.PKCS8,serialization.NoEncryption())).decode()
 public=base64.b64encode(key.public_key().public_bytes(serialization.Encoding.DER,serialization.PublicFormat.SubjectPublicKeyInfo)).decode()
 suffix='seed-'+run[:12]
 body={'location':'southeastasia','properties':{'managedEnvironmentId':ENV.removeprefix('https://management.azure.com'),
  'configuration':{'activeRevisionsMode':'Single','secrets':[{'name':'synthetic-seed-signing','value':private}]},
  'template':{'revisionSuffix':suffix,'containers':[{'name':'synthetic-dp','image':IMAGE,'resources':{'cpu':0.5,'memory':'1Gi'},
   'command':['sh'],'args':['-c','umask 077; exec dotnet /app/DpAppFilesCompat.dll --phase seed --root /mnt/uninet/github-keyring/rehearsal/'+run],
   'env':[{'name':'SYNTHETIC_RUN_ID','value':run},{'name':'SYNTHETIC_CHALLENGE','value':challenge},{'name':'SYNTHETIC_IMAGE','value':IMAGE},{'name':'SYNTHETIC_SIGNING_KEY','secretRef':'synthetic-seed-signing'}],
   'volumeMounts':[{'volumeName':'dp-share','mountPath':'/mnt/uninet/github-keyring'}]}],
   'scale':{'minReplicas':1,'maxReplicas':1},'volumes':[{'name':'dp-share','storageType':'AzureFile','storageName':'uninet-dp-smb','mountOptions':OPTIONS}]}}}
 JOURNAL.mkdir(mode=0o700)
 persist('intent.json',{'stage':'BEFORE_SINGLE_PUT','runId':run,'challenge':challenge,'publicKey':public,'image':IMAGE,'scope':APP,'expectedRevision':'uninet-dp-files-compat--'+suffix,'mountOptions':OPTIONS,'maxMinutes':30,'productionBaselineDigest':hashlib.sha256(json.dumps(stable,sort_keys=True).encode()).hexdigest(),'time':time.time()})
 _,fresh=call('GET',PROD+API)
 need(fresh['properties']['template']==p['template'] and fresh['properties']['configuration']==p['configuration'],'PRODUCTION_CHANGED_BEFORE_PUT')
 stage='PUT_ONCE';write=True
 status,created=call('PUT',APP+API,body)
 persist('response.json',{'http':status,'state':created.get('properties',{}).get('provisioningState'),'writeAttempts':1})
 print(json.dumps({'status':'PUT_SUBMITTED_REQUIRES_READBACK','http':status,'runId':run,'journal':str(JOURNAL),'writeAttempts':1}))
except Exception as e:
 result={'status':'STOP_RECONCILE_NO_RETRY','stage':stage,'type':type(e).__name__,'writeMayHaveBeenSubmitted':write,'safeError':str(e) if type(e) is RuntimeError else 'RESPONSE_OR_TRANSPORT_FAILURE'}
 if JOURNAL.exists():
  try:persist('stop.json',result)
  except Exception:pass
 print(json.dumps(result))
