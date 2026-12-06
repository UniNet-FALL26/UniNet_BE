import json,subprocess
sub="395259d2-88e2-44e1-8d0e-4d0c4973fde7"
base="https://management.azure.com/subscriptions/"+sub+"/resourceGroups/rg-uninet-student"
app=base+"/providers/Microsoft.App/containerApps/uninet-backend-api"
api="?api-version=2024-03-01"
def az(args):
 p=subprocess.run(["az"]+args+["--only-show-errors","-o","json"],capture_output=True,text=True,timeout=45)
 if p.returncode:raise RuntimeError("READ_UNAVAILABLE")
 return json.loads(p.stdout)
def get(u):return az(["rest","--method","get","--url",u])
a=az(["account","show"]);assert a["id"]==sub and a["state"]=="Enabled"
d=get(app+api);p=d["properties"];revision=p["latestReadyRevisionName"]
r=get(app+"/revisions/"+revision+api)
deploy=get(base+"/providers/Microsoft.Resources/deployments?api-version=2022-09-01")
assert not deploy.get("nextLink") and all(x["properties"]["provisioningState"] in ["Succeeded","Failed","Canceled"] for x in deploy["value"])
e=get(base+"/providers/Microsoft.App/managedEnvironments/uninet-env"+api)
env=[]
for x in p["template"]["containers"][0]["env"]:
 n=x["name"]
 if n.startswith(("GitHub","BackgroundWorkers","Cors","ASPNETCORE_ENVIRONMENT","UNINET_SKIP")):
  y={"name":n,"present":bool(x.get("secretRef") or x.get("value")),"secretRef":x.get("secretRef")}
  if n.endswith(("Enabled","ValidateDeployment","CallbackUrl")) or "ReturnTargets" in n or n.startswith("Cors__"):y["publicValue"]=x.get("value")
  env.append(y)
fresh=get(app+api)["properties"]
assert fresh["template"]==p["template"] and fresh["configuration"]==p["configuration"]
print(json.dumps({"status":"AZURE_READ_PREFLIGHT_PASS","subscription":sub,"revision":revision,"latest":p["latestRevisionName"],"health":r["properties"].get("healthState"),"active":r["properties"].get("active"),"env":env,"secretNames":[x["name"] for x in p["configuration"].get("secrets",[])],"volumes":p["template"].get("volumes"),"mounts":p["template"]["containers"][0].get("volumeMounts"),"workloadProfiles":e["properties"].get("workloadProfiles"),"competingDeployments":False,"metadataStable":True,"azureWrites":0}))
