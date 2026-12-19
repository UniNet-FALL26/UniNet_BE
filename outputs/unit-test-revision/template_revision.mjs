import fs from 'node:fs/promises';
import {createRequire} from 'node:module';
import {pathToFileURL} from 'node:url';
const require=createRequire('C:/Users/Thinkpad/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/a.js');
const {FileBlob,SpreadsheetFile}=await import(pathToFileURL(require.resolve('@oai/artifact-tool')).href);
const dir='D:/SEP490/UniNet_BE/outputs/unit-test-revision';
// Use the original workbook (metadata-only import compatibility fix); no edits to any original sheet.
const wb=await SpreadsheetFile.importXlsx(await FileBlob.load(dir+'/normalized.xlsx'));
const existing=JSON.parse(await fs.readFile(dir+'/additions.json','utf8'));
const extra=JSON.parse(await fs.readFile(dir+'/messaging_friendship.json','utf8'));
const items=[...existing,...extra];
const navy='#000080',orange='#FF9900',black='#000000',white='#FFFFFF';
function col(k){let a='';while(k){k--;a=String.fromCharCode(65+k%26)+a;k=Math.floor(k/26)}return a;}
function set(s,addr,v){s.getRange(addr).values=[[v]];}
function merge(s,range){s.getRange(range).merge();}
function form(s,addr,v){s.getRange(addr).formulas=[[v]];}
function border(r,style='thin'){r.format.borders={preset:'all',style,color:black};}
let total=0;
for(const [index,item] of items.entries()){
 const s=wb.worksheets.add(item.name),cases=item.cases,n=cases.length,last=col(n+5),endCol=col(Math.max(n+5,20)),code=`UT${String(87+index).padStart(3,'0')}`;
 total+=n;
 // Exactly the common template's columns and row groups: summary A2:T7, UTCID in row 9, A=section, B=group, D=value, E=orange gutter, F onward=O matrix.
 const rows=[]; const add=(section,group,value,flags=[])=>{rows.push([section,group,null,value,null,...cases.map((_,i)=>flags.includes(i)?'O':null)]);};
 const group=(section,label,field,common=null)=>{
   add(section,label,null);
   if(common){add(null,null,common,cases.map((_,i)=>i));return;}
   const m=new Map();for(let i=0;i<n;i++){const value=cases[i][field];if(!m.has(value))m.set(value,[]);m.get(value).push(i);}
   for(const [v,ids] of m)add(null,null,v,ids);
 };
 const fixture=item.class==='MessagingService'||item.class==='FriendshipService'?'SQLite :memory: DB fresh per case. A=Alice, B=Bob, C=Carol/Charlie, D=Dan; seed active accounts and profiles. C1/C2=conversation IDs; G1/G2=group IDs; M1/M2=message IDs; K1/K2=unique ClientMessageId GUIDs; F1=friendship/file ID per context; P1=project ID. Use IDs from fixture rows.':'Fresh isolated DB or unit fixture per case; seed the rows referenced by ID aliases (S1, A1, AS1, V1, PK1, P1). T0 is fixture clock; generate exact repeated strings as stated.';
 add('Condition','Precondition',null);add(null,null,fixture,cases.map((_,i)=>i));
 const pre=new Map();for(let i=0;i<n;i++){const v=cases[i][0];if(!pre.has(v))pre.set(v,[]);pre.get(v).push(i);}for(const[v,ids]of pre)add(null,null,v,ids);
 group(null,'Input / Arguments',1);
 group(null,'Execution steps',0,`1. Arrange selected precondition and capture initial DB counts/state. 2. Invoke ${item.method} with selected arguments. 3. Assert selected return/exception and DB changes; reload from DB before persistence assertions.`);
 group('Confirm','Return / Exception',2);group(null,'Database confirmation',3);
 const rr=10+rows.length,final=rr+3;
 // Data writes before merges.
 const top=Array.from({length:6},()=>Array(20).fill(null));
 top[0][0]='Function Code';top[0][2]=code;top[0][5]='Function Name';top[0][11]=item.method;
 top[1][0]='Created By';top[1][5]='Executed By';
 top[2][0]='Lines  of code';top[2][5]='Lack of test cases';top[2][11]='N/A';
 top[3][0]='Test requirement';top[3][2]=`Verify ${item.class}.${item.method}; source: ${item.source}.`;
 top[4][0]='Passed';top[4][2]='Failed';top[4][5]='Untested';top[4][11]='N/A/B';top[4][14]='Total Test Cases';
 s.getRange('A2:T7').values=top;
 const header=Array(5).fill(null).concat(cases.map((_,i)=>`UTCID${String(i+1).padStart(2,'0')}`));
 s.getRange(`A9:${last}9`).values=[header];s.getRange(`A10:${last}${rr-1}`).values=rows;
 const result=[['Result','Type(N : Normal, A : Abnormal, B : Boundary)',null,null,null,...cases.map(c=>c[4])],[null,'Passed/Failed',null,null,null,...cases.map(()=>null)],[null,'Executed Date',null,null,null,...cases.map(()=>null)],[null,'Defect ID',null,null,null,...cases.map(()=>null)]];
 s.getRange(`A${rr}:${last}${final}`).values=result;
 // Header merges copied from original template.
 for(const r of ['A2:B2','C2:D2','F2:K2','L2:T2','A3:B3','C3:E3','F3:K3','L3:T3','A4:B4','C4:D4','F4:K4','L4:T4','A5:B5','C5:T5','A6:B6','C6:E6','F6:K6','L6:N6','O6:T6','A7:B7','C7:E7','F7:K7','O7:T7'])merge(s,r);
 for(let r=rr;r<=final;r++)merge(s,`B${r}:D${r}`);
 const base=s.getRange(`A2:${endCol}${final}`);base.format.font.name='Tahoma';base.format.font.size=8;base.format.verticalAlignment='center';
 s.getRange(`A2:T7`).format.fill=white;border(s.getRange('A2:T7'));
 for(const a of ['A2','F2','A3','F3','A4','F4','A5','A6','C6','F6','L6','O6'])s.getRange(a).format.font.bold=true;
 s.getRange('A6:T7').format.horizontalAlignment='center';s.getRange('A2:T7').format.rowHeight=15;s.getRange('A5:T5').format.rowHeight=28;s.getRange('C5:T5').format.wrapText=true;s.getRange('L2:T2').format.wrapText=true;
 s.getRange(`A9:${last}${final}`).format.fill=white;border(s.getRange(`A9:${last}${final}`));
 s.getRange(`A9:${last}9`).format.fill=navy;s.getRange(`A9:${last}9`).format.font.color=white;s.getRange(`A9:${last}9`).format.font.bold=true;s.getRange(`A9:${last}9`).format.rowHeight=42;s.getRange(`F9:${last}9`).format.horizontalAlignment='center';
 s.getRange(`A10:A${final}`).format.fill=navy;s.getRange(`A10:A${final}`).format.font.bold=true;s.getRange(`A10:A${final}`).format.font.color=white;s.getRange(`A10:A${final}`).format.horizontalAlignment='center';
 s.getRange(`E10:E${rr-1}`).format.fill=orange;
 s.getRange(`B10:D${rr-1}`).format.wrapText=true;s.getRange(`D10:D${rr-1}`).format.horizontalAlignment='right';
 s.getRange(`F10:${last}${rr-1}`).format.horizontalAlignment='center';s.getRange(`F10:${last}${rr-1}`).format.font.name='Courier New';s.getRange(`F10:${last}${rr-1}`).format.font.size=12;s.getRange(`F10:${last}${rr-1}`).format.font.bold=true;
 s.getRange(`F${rr}:${last}${final}`).format.horizontalAlignment='center';s.getRange(`F${rr}:${last}${rr+1}`).format.font.name='Courier New';s.getRange(`F${rr+2}:${last}${rr+2}`).setNumberFormat('yyyy-mm-dd');
 s.getRange(`A${rr}:${last}${rr}`).format.borders={top:{style:'double',color:black}};s.getRange(`A${final}:${last}${final}`).format.borders={bottom:{style:'double',color:black}};
 s.getRange('A:A').format.columnWidth=11;s.getRange('B:B').format.columnWidth=19;s.getRange('C:C').format.columnWidth=8;s.getRange('D:D').format.columnWidth=62;s.getRange('E:E').format.columnWidth=2.25;s.getRange(`F9:${endCol}${final}`).format.columnWidth=9;
 rows.forEach((row,i)=>{const r=10+i; if(row[1]){s.getRange(`B${r}`).format.font.bold=true;s.getRange(`A${r}:${last}${r}`).format.rowHeight=15;}else{const v=String(row[3]??'');s.getRange(`A${r}:${last}${r}`).format.rowHeight=Math.max(15, Math.min(92,14*Math.ceil(v.length/63)));}});
 s.getRange(`A${rr}:${last}${final}`).format.rowHeight=16;s.getRange(`B${rr}:D${rr}`).format.wrapText=true;
 s.freezePanes.freezeRows(9);
 form(s,'A7',`=COUNTIF(F${rr+1}:${last}${rr+1},"P")`);form(s,'C7',`=COUNTIF(F${rr+1}:${last}${rr+1},"F")`);form(s,'F7','=O7-A7-C7');
 for(const [j,t] of ['N','A','B'].entries())form(s,col(12+j)+'7',`=COUNTIF(F${rr}:${last}${rr},"${t}")`);form(s,'O7',`=COUNTA(F9:${last}9)`);
 console.log(item.name,n,rr,final);
}
wb.recalculate();
console.log('New sheets and tests',items.length,total);
const out=await SpreadsheetFile.exportXlsx(wb);await out.save(dir+'/UniNet_Unit Test_Messaging_Friendship.xlsx');
console.log('Saved');
// Representative rendered template-style sections for visual inspection.
try{for(const name of ['Change_Password','Chat_Send_Message','Friend_Send_Request']){const b=await wb.render({sheetName:name,range:'A2:K25',scale:1.15});await fs.writeFile(dir+'/'+name+'.png',new Uint8Array(await b.arrayBuffer()));}}catch(e){console.log('Render limitation:',e.message);}
