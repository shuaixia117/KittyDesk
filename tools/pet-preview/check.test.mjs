import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtemp, writeFile, rm } from 'node:fs/promises';
import { join } from 'node:path';
import { tmpdir } from 'node:os';
import { deflateSync } from 'node:zlib';
import { checkPack, parsePack } from './check.mjs';

function manifest(){
  return {canvasWidth:64,canvasHeight:64,bodyHeight:60,anchor:{x:32,y:60},
    actions:{idle:{zones:{head:{x:5,y:5,w:36,h:28}},frames:[{file:'idle.png',ms:180}]}}};
}
function png(){
  function u32(n){const t=Buffer.alloc(4);t.writeUInt32BE(n>>>0);return t;}
  function chunk(type,bytes){
    const v=Buffer.concat([Buffer.from(type),bytes]);let c=-1;
    for(const b of v){c^=b;for(let i=0;i<8;i++)c=c&1?0xedb88320^(c>>>1):c>>>1;}
    return Buffer.concat([u32(bytes.length),v,u32(~c)]);
  }
  return Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),
    chunk('IHDR',Buffer.concat([u32(64),u32(64),Buffer.from([8,6,0,0,0])])),
    chunk('IDAT',deflateSync(Buffer.alloc((64*4+1)*64))),chunk('IEND',Buffer.alloc(0))]);
}
async function fixture(t,m,img=png()){
  const dir=await mkdtemp(join(tmpdir(),'kittydesk-test-'));
  t.after(()=>rm(dir,{recursive:true,force:true}));
  await writeFile(join(dir,'pet.json'),JSON.stringify(m));
  await writeFile(join(dir,'idle.png'),img);
  return dir;
}
test('单帧待机',async t=>{
  const r=await checkPack(await fixture(t,manifest()));
  assert.equal(r.files.length,1);assert.equal(r.total,1);
});
test('模板编号与帧复用',()=>{
  const m=manifest();m.actions.blink={pattern:'blink/{n}.png',count:2,frameMs:66};m.actions.tail=m.actions.idle;
  const r=parsePack(JSON.stringify(m));assert.equal(r.total,4);assert.equal(r.files.length,3);
  assert.equal(r.manifest.actions.blink.frames[1].file,'blink/001.png');
});
test('路径不能超出包',()=>{
  for(const file of ['../x.png','..\\x.png','C:/x.png','/x.png','https://domain/x.png']){
    const m=manifest();m.actions.idle.frames[0].file=file;
    assert.throws(()=>parsePack(JSON.stringify(m)),/路径/);
  }
});
test('缺少待机',()=>assert.throws(()=>parsePack(JSON.stringify({...manifest(),actions:{}})),/idle/));
test('接触帧越界',()=>{
  const m=manifest();m.actions.pounce={...m.actions.idle,contactFrame:1};
  assert.throws(()=>parsePack(JSON.stringify(m)),/contactFrame/);
});
test('缺少文件',async t=>{
  const m=manifest();m.actions.idle.frames[0].file='missing.png';
  await assert.rejects(checkPack(await fixture(t,m)),/missing.png/);
});
test('图片尺寸和清单不同',async t=>{
  const m=manifest();m.canvasWidth=63;
  await assert.rejects(checkPack(await fixture(t,m)),/尺寸/);
});
test('PNG 校验和错误',async t=>{
  const image=png();image[45]^=1;
  await assert.rejects(checkPack(await fixture(t,manifest(),image)),/校验失败/);
});
