import openpyxl, json, re
w=openpyxl.load_workbook('outputs/unit-test-revision/input.xlsx',read_only=True)
out={}
for s in list(w)[4:]:
    group=''; rows=[]
    for i,row in enumerate(s.iter_rows(min_row=9,max_row=130,max_col=45,values_only=True),9):
        if row[1]: group=str(row[1])
        if any(v is not None for v in row): rows.append([i,group,*row[:5],*row[5:]])
    out[s.title]=rows
with open('outputs/unit-test-revision/inspect.json','w',encoding='utf8') as f:json.dump(out,f,ensure_ascii=False,default=str)
for name,rows in out.items():
    print('###',name)
    for r in rows:
        if r[2] in ('Confirm','Result'): break
        if r[5]:print(r[0],r[1],':',r[5])
