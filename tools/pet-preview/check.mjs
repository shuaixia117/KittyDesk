// Use the offline viewer's exact manifest and PNG checks without opening a browser.
import { readFile, realpath } from 'node:fs/promises';
import { resolve, relative, sep, isAbsolute } from 'node:path';
import { pathToFileURL } from 'node:url';
import { runInNewContext } from 'node:vm';
import { inflateSync } from 'node:zlib';

const viewer = await readFile(new URL('./KittyDesk-Preview.html', import.meta.url), 'utf8');
const code = viewer.split('<script id="core">')[1].split('</script>')[0];
// Only checked-in code is run. Pack data always goes through JSON.parse.
export const {parsePack, inspectPNG} = runInNewContext(code + '\n;({parsePack,inspectPNG})', {});

function checkRows(bytes) {
  const w=bytes.readUInt32BE(16), h=bytes.readUInt32BE(20);
  const depth=bytes[24], type=bytes[25], lace=bytes[28];
  const valid={0:[1,2,4,8,16],2:[8,16],3:[1,2,4,8],4:[8,16],6:[8,16]};
  if(!valid[type]?.includes(depth)||bytes[26]||bytes[27]||lace>1) throw new Error('PNG 格式错误');
  const bits=depth*({0:1,2:3,3:1,4:2,6:4})[type];
  const parts=[];
  let palette=false;
  for(let i=8;i+12<=bytes.length;){
    const n=bytes.readUInt32BE(i), tag=bytes.toString('ascii',i+4,i+8);
    if(tag==='IDAT')parts.push(bytes.subarray(i+8,i+8+n));
    if(tag==='PLTE'&&n>0&&n<=768&&n%3===0)palette=true;
    if(tag==='IEND')break;
    i+=n+12;
  }
  if(type===3&&!palette) throw new Error('缺少有效的 PNG 调色板');
  const passes = lace ? [[0,0,8,8],[4,0,8,8],[0,4,4,8],[2,0,4,4],[0,2,2,4],[1,0,2,2],[0,1,1,2]] : [[0,0,1,1]];
  const rows=[];
  let size=0;
  for(const [x,y,dx,dy] of passes){
    const wide=Math.ceil((w-x)/dx), high=Math.ceil((h-y)/dy);
    if(wide<=0||high<=0)continue;
    const stride=1+Math.ceil(wide*bits/8);
    for(let row=0;row<high;row++){rows.push(size);size+=stride;}
  }
  const pixels=inflateSync(Buffer.concat(parts),{maxOutputLength:size});
  if(pixels.length!==size || rows.some(offset=>pixels[offset]>4))throw new Error('PNG 像素行无效');
}

async function localFile(root,file){
  const full=await realpath(resolve(root,file));
  const child=relative(root,full);
  if(!child||child==='..'||child.startsWith('..'+sep)||isAbsolute(child))throw new Error('路径指向素材目录之外');
  return readFile(full);
}

export async function checkPack(path){
  const root=await realpath(path);
  const result=parsePack((await localFile(root,'pet.json')).toString('utf8'));
  for(const file of result.files){
    try{
      const bytes=await localFile(root,file);
      if(!inspectPNG(bytes,result.manifest))result.warnings.push(file+' 没有透明通道');
      checkRows(bytes);
    }catch(error){throw new Error(file+' · '+error.message);}
  }
  return result;
}
if(process.argv[1] && pathToFileURL(resolve(process.argv[1])).href===import.meta.url){
  if(process.argv.length!==3){
    console.error('用法  node check.mjs <含有 pet.json 的目录>');
    process.exitCode=2;
  }else{
    try{
      const r=await checkPack(process.argv[2]);
      console.log(Object.keys(r.manifest.actions).length+' 个动作 · '+r.total+' 帧次 · '+r.files.length+' 张 PNG');
      for(const w of r.warnings)console.warn('提醒 · '+w);
    }catch(error){console.error('检查未通过 · '+error.message);process.exitCode=1;}
  }
}
