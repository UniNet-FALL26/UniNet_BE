import fs from 'node:fs/promises';
import {createRequire} from 'node:module';
import {pathToFileURL} from 'node:url';
const require=createRequire('C:/Users/Thinkpad/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules/a.js');
const {FileBlob,SpreadsheetFile}=await import(pathToFileURL(require.resolve('@oai/artifact-tool')).href);
const dir='D:/SEP490/UniNet_BE/outputs/unit-test-revision', p=dir+'/UniNet_Unit Test_Messaging_Friendship.xlsx';
const wb=await SpreadsheetFile.importXlsx(await FileBlob.load(p));
const s=wb.worksheets.getItem('Chat_Direct');
const vals=s.getRange('D10:D40').values;
for(let i=0;i<vals.length;i++){const v=vals[i][0];if(v==='ConversationId=null; relationship=strangers')s.getRange(`D${i+10}`).values=[['ConversationId=null; Peer.AccountId=B; IsBlocked=false']];if(v==='ConversationId=C1; relationship=strangers')s.getRange(`D${i+10}`).values=[['ConversationId=C1; Peer.AccountId=B; IsBlocked=false']];}
// Replace ambiguous fixture references in the appended sheets using the first matching concrete precondition.
const items=JSON.parse(await fs.readFile(dir+'/additions.json','utf8'));
for(const item of items){const sh=wb.worksheets.getItem(item.name),v=sh.getRange('D12:D25').values;const first=item.cases[0][0];for(let i=0;i<v.length;i++){if(typeof v[i][0]==='string'&&/^same fixture$/i.test(v[i][0]))sh.getRange(`D${i+12}`).values=[[first]];}}
wb.recalculate();const f=await SpreadsheetFile.exportXlsx(wb);await f.save(dir+'/UniNet_Unit Test_Messaging_Friendship_Final.xlsx');console.log('Saved final');
