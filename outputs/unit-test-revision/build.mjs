import fs from 'node:fs/promises';
import {createRequire} from 'node:module';
import {pathToFileURL} from 'node:url';
const require=createRequire('C:/Users/Thinkpad/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/a.js');
const {FileBlob,SpreadsheetFile}=await import(pathToFileURL(require.resolve('@oai/artifact-tool')).href);
const dir='D:/SEP490/UniNet_BE/outputs/unit-test-revision';
const wb=await SpreadsheetFile.importXlsx(await FileBlob.load(dir+'/normalized.xlsx'));
console.log('Imported', (await wb.inspect({kind:'sheet',include:'id,name',maxChars:600})).ndjson);
const data=JSON.parse(await fs.readFile(dir+'/inspect.json','utf8'));
const edits=JSON.parse(await fs.readFile(dir+'/edits.json','utf8'));
for(const [sheet,changes] of Object.entries(edits)){const s=wb.worksheets.getItem(sheet);for(const [addr,value] of Object.entries(changes)){const r=s.getRange(addr);r.values=[[value]];r.format.wrapText=true;const rr=Number(addr.match(/\d+/)[0]);if(addr.startsWith('D'))r.format.rowHeight=42;else if(rr===25||rr===35||rr===36){r.format.columnWidth=42;r.format.rowHeight=95;}}
 const records=data[sheet], result=records.find(r=>r[2]==='Result');
 if(result){const header=records.find(r=>r[0]===9);for(const [addr] of Object.entries(changes)){if(!/^D\d+$/.test(addr))continue;const row=records.find(r=>r[0]===Number(addr.slice(1)));if(!row||row[0]>=result[0]||/^Exact preconditions|^Expected result|^Source reference/.test(changes[addr]))continue;for(let i=7;i<header.length;i++)if(header[i]&&row[i]==='O'){s.getCell(result[0],i-2).clear({applyTo:'contents'});s.getCell(result[0]+1,i-2).clear({applyTo:'contents'});}}}
}
// Correct the mislabelled registration matrix (source originally described company verification).
const reg=wb.worksheets.getItem('Register_Student');reg.getRange('B10:K26').clear({applyTo:'contents'});
reg.getRange('B10:D26').values=[['Precondition',null,'Isolated database; existing emails seeded only where stated'],[null,null,'Account with student01@example.test not present'],[null,null,'Account with student01@example.test exists'],[null,null,'No prior account'],[null,null,null],['Exact input',null,null],[null,null,'FullName; Email; Password; ConfirmPassword; UniversityName; Major'],[null,null,'Invoke AuthService.RegisterStudent; verify returned account or exception'],[null,null,'Assert account/profile persistence or no mutation'],['Return',null,'Expected result'],[null,null,'AuthResponse; Role=Student; normalized email'],[null,null,'AuthException; no new account/profile'],['Exception',null,null],[null,null,'INVALID_PASSWORD'],[null,null,'PASSWORD_MISMATCH'],[null,null,'EMAIL_ALREADY_EXISTS'],[null,null,'INVALID_PROFILE']];
const regInputs=['Test Student; student01@example.test; Student123; Student123; FPT; SE','Test Student; student01@example.test; A1aaaaaa; A1aaaaaa; FPT; "a" ×255','Test Student; student01@example.test; abc1234; abc1234; FPT; SE','Test Student; student01@example.test; Student123; Student124; FPT; SE','Test Student; student01@example.test; Student123; Student123; FPT; SE','Test Student; student01@example.test; Student123; Student123; FPT; "a" ×256'];
for(let i=0;i<6;i++){const c=5+i;reg.getCell(i===4?11:10,c).values=[['O']];reg.getCell(15,c).values=[[regInputs[i]]];reg.getCell(16,c).values=[['1. Arrange DB. 2. Call RegisterStudent. 3. Assert return and DB.']];reg.getCell(17,c).values=[[i<2?'One Student account and profile created':'No new account or profile']];reg.getCell(i<2?19:20,c).values=[['O']];if(i>=2)reg.getCell(21+i-1,c).values=[['O']];}
reg.getRange('F16:K18').format.wrapText=true;reg.getRange('F16:K16').format.columnWidth=38;reg.getRange('F16:K18').format.rowHeight=78;reg.getRange('F28:K30').clear({applyTo:'contents'});reg.getRange('C5').values=[['AuthService.RegisterStudent – account registration (not partner verification)']];reg.getRange('F27:K27').values=[['N','B','B','A','A','B']];
const retired=wb.worksheets.getItem('Approve_Project');retired.getRange('C5').values=[['RETIRED: project moderation removed; historical cases only, not current execution scope.']];
const guide=wb.worksheets.getItem('Guideline');
const instructions=['2.4. Reproducible test data and execution','Arrange: use isolated test DB. Seed each case independently; never use production accounts or payment links.','Fixture IDs: S1=student/creator (student01@example.test); S2=student/member (student02@example.test); A1/A2=assessors; P1=project; V1=verification; AS1=assignment; SP1=active specialization; PK1=active package. Use generated IDs from the seeded rows, not the display aliases.','T0 = fixed test clock; when a service uses UtcNow directly, set timestamps relative to DateTimeOffset.UtcNow at fixture setup. +07:00 is Vietnam local time. For "a" repeated N, generate exactly N characters.','Act: choose one UTCID column; set every condition marked O, fill the exact value stated; call the service function from Functions (mock external providers). For the extended sheets, use the arguments in the test column.','Assert: check the expected return, exception code and status, and database state before/after. For negative cases, verify no unintended mutation.','Results: N=Normal, A=Abnormal, B=Boundary. Enter P/F and date only after running the exact case. Newly specified data or new cases are untested. Prior results in the original workbook are historical.','Approve_Project is retained as historical coverage only; current project moderation has been retired. Some API/browser scenarios are integration or system tests, not pure unit tests.'];
for(let i=0;i<instructions.length;i++){const rr=50+i;guide.getRange(`A${rr}:D${rr}`).merge();guide.getRange(`A${rr}`).values=[[instructions[i]]];guide.getRange(`A${rr}:D${rr}`).format.wrapText=true;guide.getRange(`A${rr}:D${rr}`).format.rowHeight=i===0?22:42;}
const cover=wb.worksheets.getItem('Cover');cover.getRange('F6').values=[[4]];cover.getRange('B6').formulas=[['=B5&"_001_v"&F6&".0"']];cover.getRange('A11:F11').values=[['2026-12-18',4,'Unit test specification','A,M','Concrete inputs, revised registration and verification cases; 12 new function groups / 56 cases.','Backend source + UniNet.Tests']];cover.getRange('A11:F11').format.wrapText=true;cover.getRange('A11:F11').format.rowHeight=46;
console.log('Edited',Object.keys(edits).length);
// Added cases use same column-by-case layout and Condition / Confirm / Result sections.
const additions=JSON.parse(await fs.readFile(dir+'/additions.json','utf8'));
const functions=wb.worksheets.getItem('Functions'), stats=wb.worksheets.getItem('Statistics');
let row=96;
stats.getRange('A97:I103').clear({applyTo:'contents'});
for(const item of additions){
 const s=wb.worksheets.add(item.name), n=item.cases.length, end=5+n;
 const col=k=>{let a='';while(k){k--;a=String.fromCharCode(65+k%26)+a;k=Math.floor(k/26)}return a};
 const last=col(end), ref=`F:${last}`;
 s.getRange('A2:C2').values=[['Function Code',null,`UT${String(row-9).padStart(3,'0')}`]];s.getRange('F2').values=[['Function Name']];s.getRange('L2').values=[[item.method]];
 s.getRange('A4').values=[['Lines of code']];s.getRange('C4').values=[['Not measured']];s.getRange('F4').values=[['Lack of test cases']];s.getRange('L4').values=[['N/A']];
 s.getRange('A5').values=[['Test requirement']];s.getRange('C5').values=[[item.method]];
 s.getRange('A6:O6').values=[['Passed',null,'Failed',null,null,'Untested',null,null,null,null,null,'N/A/B',null,null,'Total Test Cases']];
 s.getRange('A7').formulas=[[`=COUNTIF(F17:${last}17,"P")`]];s.getRange('C7').formulas=[[`=COUNTIF(F17:${last}17,"F")`]];s.getRange('F7').formulas=[['=O7-A7-C7']];
 for(const [i,t] of ['N','A','B'].entries())s.getCell(6,11+i).formulas=[[`=COUNTIF(F16:${last}16,"${t}")`]];s.getRange('O7').formulas=[[`=COUNTA(F9:${last}9)`]];
 s.getRange(`F9:${last}9`).values=[item.cases.map((_,i)=>`UTCID${String(i+1).padStart(2,'0')}`)];
 s.getRange('A10:D19').values=[['Condition','Precondition',null,'Arrange / seed'],[null,'Input',null,'Exact request / arguments'],[null,'Steps',null,'Act: invoke method'],['Confirm','Return / state',null,'Expected result'],[null,'Database',null,'Expected persistence / side effects'],[null,'Source',null,'Method / test reference'],['Result','Type(N : Normal, A : Abnormal, B : Boundary)',null,null],[null,'Passed/Failed',null,null],[null,'Executed Date',null,null],[null,'Defect ID',null,null]];
 for(let i=0;i<n;i++){const c=item.cases[i];s.getRange(`$${col(i+6)}10:$${col(i+6)}16`.replaceAll('$','')).values=[[c[0]],[c[1]],[`1. Arrange fixture.\n2. Call ${item.method} with input.\n3. Assert result and persisted state.`],[c[2]],[c[3]],[item.source],[c[4]]];}
 s.getRange(`A2:${last}19`).format.font.name='Arial';s.getRange(`A2:${last}19`).format.font.size=10;
 s.getRange(`A9:${last}19`).format.borders={preset:'all',style:'thin',color:'#B0B0B0'};
 s.getRange(`A9:${last}9`).format.fill='#D9E1F2';s.getRange(`A9:${last}9`).format.font.bold=true;
 s.getRange(`A10:E19`).format.fill='#E7E6E6';s.getRange(`F10:${last}16`).format.wrapText=true;s.getRange(`F10:${last}15`).format.rowHeight=86;s.getRange(`F9:${last}19`).format.columnWidth=42;s.getRange('A:A').format.columnWidth=15;s.getRange('B:B').format.columnWidth=24;s.getRange('D:D').format.columnWidth=24;s.freezePanes.freezeRows(9);
 functions.getRange(`A${row}:H${row}`).values=[[row-10,item.module,item.class,item.method,`UT${String(row-9).padStart(3,'0')}`,item.name,item.source,'Isolated seeded DB; call service directly']];functions.getRange(`A${row}:H${row}`).format.wrapText=true;functions.getRange(`A${row}:H${row}`).format.rowHeight=32;
 const sr=row+1;stats.getRange(`A${sr}:B${sr}`).values=[[row-10,item.name]];stats.getRange(`C${sr}:I${sr}`).formulas=[['A','C','F','L','M','N','O'].map(c=>`='${item.name}'!${c}7`)];
 row++;
}
// Refresh the stats on all existing rows from sheet-level totals, including revised cases.
const aliases={'Create_Student_Profile\n\nCreate_Student_Profile2':['Create_Student_Profile','Create_Student_Profile2'],'Delete_Availability':['Delete_Availabilty'],'Student_Get_Submitted_Applications':['Student_Get_Submitted_Applicati'],'Company_Submit_Verification_Form':['Company_Submit_Verification_For'],'Company_Submit_Verification_Documents':['Company_Submit_Verification_Doc']};
const excelCol=k=>{let a='';while(k){k--;a=String.fromCharCode(65+k%26)+a;k=Math.floor(k/26)}return a};
for(const [name,records] of Object.entries(data)){
 const s=wb.worksheets.getItem(name), head=records.find(a=>a[0]===9), result=records.find(a=>a[2]==='Result');if(!head||!result)continue;
 const lastIndex=head.reduce((max,v,i)=>i>=7&&v!=null?i:max,7),last=excelCol(lastIndex-1), rr=result[0];
 s.getRange('A7').formulas=[[`=COUNTIF(F${rr+1}:${last}${rr+1},"P")`]];s.getRange('C7').formulas=[[`=COUNTIF(F${rr+1}:${last}${rr+1},"F")`]];s.getRange('F7').formulas=[['=O7-A7-C7']];
 for(const [i,t] of ['N','A','B'].entries())s.getCell(6,11+i).formulas=[[`=COUNTIF(F${rr}:${last}${rr},"${t}")`]];s.getRange('O7').formulas=[[`=COUNTA(F9:${last}9)`]];
}
for(let r=11;r<=95;r++){const name=functions.getRange(`F${r}`).values[0][0], names=aliases[name]??(data[name]?[name]:[]);if(names.length)stats.getRange(`C${r+1}:I${r+1}`).formulas=[['A','C','F','L','M','N','O'].map(c=>'='+names.map(n=>`'${n}'!${c}7`).join('+'))];}
stats.getRange(`B${row+1}`).values=[['Sub total']];stats.getRange(`C${row+1}:I${row+1}`).formulas=[['C','D','E','F','G','H','I'].map(c=>`=SUM(${c}12:${c}${row})`)];
for(const [i,label] of ['Test coverage','Test successful coverage','Normal case','Abnormal case','Boundary case'].entries()){const rr=row+3+i;stats.getRange(`B${rr}`).values=[[label]];stats.getRange(`D${rr}`).formulas=[[`=IFERROR((${['C'+(row+1)+'+D'+(row+1),'C'+(row+1),'F'+(row+1),'G'+(row+1),'H'+(row+1)][i]})*100/I${row+1},0)`]];stats.getRange(`E${rr}`).values=[['%']];}
wb.recalculate();
console.log('Exporting');const output=await SpreadsheetFile.exportXlsx(wb);await output.save(dir+'/UniNet_Unit Test_Updated.xlsx');
console.log('Saved');

