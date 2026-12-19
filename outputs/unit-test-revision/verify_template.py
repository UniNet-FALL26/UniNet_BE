import json, zipfile, openpyxl
from pathlib import Path
p=Path('outputs/unit-test-revision')
src=openpyxl.load_workbook(p/'input.xlsx',read_only=True,data_only=False)
out=openpyxl.load_workbook(p/'UniNet_Unit Test_Messaging_Friendship.xlsx',read_only=True,data_only=False)
cached=openpyxl.load_workbook(p/'UniNet_Unit Test_Messaging_Friendship.xlsx',read_only=True,data_only=True)
items=json.loads((p/'additions.json').read_text(encoding='utf-8'))+json.loads((p/'messaging_friendship.json').read_text(encoding='utf-8-sig'))
assert out.sheetnames[:len(src.sheetnames)]==src.sheetnames
assert out.sheetnames[len(src.sheetnames):]==[x['name'] for x in items]
assert zipfile.ZipFile(p/'UniNet_Unit Test_Messaging_Friendship.xlsx').testzip() is None
for name in ['Cover','Guideline','Functions','Statistics']:
    a=list(src[name].iter_rows(min_row=1,max_row=110,max_col=20,values_only=True));b=list(out[name].iter_rows(min_row=1,max_row=110,max_col=20,values_only=True))
    diff=[(i+1,j+1,v,w) for i,(r,s) in enumerate(zip(a,b)) for j,(v,w) in enumerate(zip(r,s)) if v!=w]
    print(name,'changed cells',len(diff),diff[:3]); assert not diff
total=0
for item in items:
    sheet=out[item['name']];n=len(item['cases']); rows=list(sheet.iter_rows(min_row=9,max_row=150,max_col=n+5,values_only=True));
    assert rows[0][5:]==tuple(f'UTCID{i+1:02}' for i in range(n));
    res=next(i for i,r in enumerate(rows) if r[0]=='Result');confirm=next(i for i,r in enumerate(rows) if r[0]=='Confirm');
    assert rows[1][0]=='Condition' and confirm<res
    assert all(v in (None,'O') for r in rows[1:res] for v in r[5:]);
    assert all(sum(r[c]=='O' for r in rows[1:confirm])>=3 and sum(r[c]=='O' for r in rows[confirm:res])==2 for c in range(5,n+5));
    assert rows[res][5:]==tuple(t[4] for t in item['cases']); assert all(v is None for r in rows[res+1:res+4] for v in r[5:]);
    assert cached[item['name']]['O7'].value==n and cached[item['name']]['F7'].value==n
    total+=n
print('Verified',len(out.sheetnames),'sheets;',len(items),'appended;',total,'new/reformatted test cases.')
print('Direct expected rows', [r[3] for r in out['Chat_Direct'].iter_rows(min_row=10,max_row=60,max_col=4,values_only=True) if r[3] and 'ConversationId=' in str(r[3])])
