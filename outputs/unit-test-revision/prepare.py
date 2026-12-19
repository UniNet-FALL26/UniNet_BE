import json,re,zipfile,xml.etree.ElementTree as ET,posixpath
from pathlib import Path
P=Path('outputs/unit-test-revision'); data=json.loads((P/'inspect.json').read_text(encoding='utf8')); edits={}
def put(s,a,v): edits.setdefault(s,{})[a]=v
M={
'Login':{14:'student01@example.test (registered, Active)',15:'STUDENT01@EXAMPLE.TEST (same registered account)',16:'student01.example.test (missing @)',17:'"a" repeated 246 + "@example.test" (259 chars)',18:'unknown@example.test (not seeded)',20:'Student123 (stored password)',21:'"A1" + "a" repeated 1022 (1024 chars, seeded hash)',22:'"A1" + "a" repeated 1023 (1025 chars)',23:'Wrong123',31:'deviceId="test-device-01"; deviceName="Test browser"'},
'Register_Student':{11:'No account with student01@example.test; isolated DB',12:'Account with student01@example.test already exists',13:'No existing account; FullName=""',14:'No existing account; email="student.example.test"',16:'FullName="Test Student"; Email="student01@example.test"; Password=ConfirmPassword="Student123"; UniversityName="FPT"; Major="SE"',17:'Password=ConfirmPassword="A1aaaaaa" (8 chars); Major="a" repeated 255',18:'Password="abc1234" (7 chars); ConfirmPassword="abc1234"'},
'Create_Project':{17:'Title="UniNet Student Project"',22:'Description="Student collaboration platform"',27:'Status=1',34:'SubmitterRole="Backend Developer"',37:'LogoUrl="https://example.test/logo.png"; Technologies=["C#","PostgreSQL"]',38:'LogoUrl="not-a-url"; Technologies=["C#"]'},
'Update_Project':{27:'Title="UniNet v2"',32:'Description="Updated project description"',43:'Details.Description="Updated details"; Features=["Login"]',44:'Details.Links=[{Label:"Repo",Url:"not-a-url"}]',45:'Timeline.StartDate=2026-12-20; ActualEndDate=2026-12-19'},
'Send_Invitation':{17:'Role="Backend Developer"',18:'Role=""',19:'Role="a" repeated 150'},'Send_Join_Request':{20:'Role="Backend Developer"',21:'Role="   "',22:'Role="a" repeated 150'},
'Approve_Project':{22:'ReviewNote="Requirements reviewed" (retired feature; do not execute)'},'Replace_Assessor':{21:'Reason="Assessor is unavailable"'},'Update_Assignment':{23:'Action=999 (undefined enum)'},
'Create_Availability':{15:'StartAt=T0+1 day at 09:00 +07:00',18:'EndAt=StartAt+2 hours (11:00 +07:00)'},'Update_Availability':{15:'id=seeded A1 interval; owner=current assessor A1',18:'StartAt=T0+2 days 09:00; EndAt=T0+2 days 11:00 (+07:00)'},'Delete_Availabilty':{15:'id=seeded A1 interval; owner=current assessor A1'},
'Submit_Report':{13:'actor=student S1 (not assigned assessor A1)',28:'Findings="Functional tests passed"; Recommendations="Add error handling" (no Summary field)',31:'Rubric=assigned UAS-SOFTWARE-PROJECT v2.0',34:'All scores set to passing level; Outcome=null; required conditions satisfied',35:'Assessment contains criterion code="unknown"; or score outside rubric scale'},
'Create_Specialization':{15:'Code="SOFTWARE"',16:'Code="software"',20:'Code="SOFT@WARE"',22:'Name="Software Engineering"'},'Assessor_Specialization':{15:'Target=A1; Active; AccountRole.Assessor',18:'SpecializationIds=[SP1] (seeded active ID)'},'Project_Specialization':{20:'projectId=00000000-0000-0000-0000-000000000099 (not seeded)',28:'SpecializationId=SP1 (seeded, IsActive=true)'},
'Create_Campaign':{17:'Title="Internship campaign"',18:'Title="a" repeated 255',22:'Content="Apply for software internship"',25:'DestinationUrl="https://example.test/jobs"',29:'MediaFile="banner.png", image/png, 1024 bytes'},'Create_Campaign_Payment':{19:'Campaign.Status=PendingPayment; PackageId=PK1 (seeded active advertisement package)'},
'Update_Campaign':{16:'Title="Updated campaign"; Content="Apply now"; DestinationUrl="https://example.test/jobs"',17:'Title=""; Content="Apply now"; DestinationUrl="https://example.test/jobs"',29:'MediaFile="banner.jpg", image/jpeg, 1024 bytes',30:'MediaFile="banner.pdf", application/pdf, 1024 bytes'},'Request_Campaign_Refund':{16:'Reason="Campaign rejected"; ManualPayingAccount="Test Bank - 123456789"',17:'Reason=""; ManualPayingAccount="Test Bank - 123456789"',18:'Reason="Campaign rejected"; ManualPayingAccount=""'},'Review_Campaign_Refund':{22:'IsApproved=true; ManualBankReference="TEST-BANK-0001"',25:'IsApproved=false; ReviewReason="Payment not eligible"'},
'Get_Feed':{13:'accountId=S1, seeded UserProfile',26:'No matching posts after author filter; authorUserId=S2 (no posts)'},'Get_Own_Posts':{16:'Page=2',19:'Page=0',20:'Page=1000001',22:'PageSize=10',25:'PageSize=0',26:'PageSize=51'},'Create_Post':{13:'currentUserId=S1 (seeded profile)',14:'currentUserId=00000000-0000-0000-0000-000000000099 (not seeded)',21:'Files=["image.png" (image/png, 1024 bytes)]',22:'Files=["empty.png" (0 bytes), "photo.jpeg" (image/jpeg, 1024 bytes)]'},
'Create_Comment':{20:'Content="Great project!"'},'Report_Post':{20:'Reason="Spam advertisement"'},'Update_Comment':{21:'Content="Updated comment"'},'Update_Post':{28:'NewFiles=["photo.png" (image/png, 1024 bytes)]',29:'NewFiles=["demo.mp4" (video/mp4, 1024 bytes)]'}}
for s,rows in data.items():
    for r in rows:
        if r[2] in ('Confirm','Result'):break
        if r[5] is None:continue
        old=str(r[5]); new=M.get(s,{}).get(r[0]);
        if not new and 'Valid UserProfile exists' in old:new='currentUserId=S1, seeded Active Student profile'
        if not new and re.search(r'(post|comment|targetComment)Id invalid',old,re.I):new=old.split('(')[0].strip()+'; ID=00000000-0000-0000-0000-000000000099 (not seeded)'
        if new:put(s,'D'+str(r[0]),new)
        # Materialize existing precise repetition markers, preserve their meaning.
        elif re.search(r'\bvalid\b|\binvalid\b',old,re.I) and '...' not in old: print('REVIEW',s,r[0],old)
# Extract existing full comments (not just abbreviated row labels) into readable case columns below the existing matrix.
z=zipfile.ZipFile(P/'input.xlsx'); ns={'m':'http://schemas.openxmlformats.org/spreadsheetml/2006/main'}
for idx,s in enumerate(data,5):
    rel=f'xl/worksheets/_rels/sheet{idx}.xml.rels'
    if rel not in z.namelist():continue
    root=ET.fromstring(z.read(rel)); targets=[x.attrib['Target'] for x in root if x.attrib.get('Type','').endswith('/comments')]
    if not targets:continue
    target=targets[0]; path=target.lstrip('/') if target.startswith('/') else posixpath.normpath(posixpath.join('xl/worksheets',target));
    if path not in z.namelist():continue
    for c in ET.fromstring(z.read(path)).findall('.//m:comment',ns):
        addr=c.attrib['ref']; col=re.match(r'([A-Z]+)9$',addr)
        if not col:continue
        content=''.join(t.text or '' for t in c.findall('.//m:t',ns))
        match=re.search(r'Inputs / preconditions:\s*(.*?)\s*Expected result:\s*(.*?)\s*Source:\s*([^\r\n]+)',content,re.S)
        if not match:continue
        letter=col.group(1); inp,expected,source=match.groups();
        # use row 25/35 existing case note rows where available; actual full text now visible.
        put(s,letter+'25',inp.strip());put(s,letter+'35',expected.strip());put(s,letter+'36',source.strip())
        put(s,'D25','Exact preconditions / input from case specification');put(s,'D35','Expected result / assertions');put(s,'D36','Source reference')
(P/'edits.json').write_text(json.dumps(edits,ensure_ascii=False),encoding='utf8')
print('Edited sheets',len(edits),'cells',sum(map(len,edits.values())))
