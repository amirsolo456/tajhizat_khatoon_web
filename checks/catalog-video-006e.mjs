import assert from 'node:assert/strict';
import {mkdtemp,readFile,readdir,rm,writeFile} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {execFileSync} from 'node:child_process';
import vm from 'node:vm';
if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci'||!process.env.Media__StoragePath)throw new Error('Disposable SQL/storage only');
const base='http://127.0.0.1:5187',cookies=new Map(),url=(p,q={})=>p+'?'+new URLSearchParams(q);
async function request(path,fields){const headers={};if(cookies.size)headers.cookie=[...cookies].map(([k,v])=>`${k}=${v}`).join('; ');const r=await fetch(base+path,{headers,redirect:'manual',...(fields?{method:'POST',body:fields instanceof FormData?fields:new URLSearchParams(fields)}:{})});for(const cookie of r.headers.getSetCookie()){const pair=cookie.split(';')[0],i=pair.indexOf('=');if(pair.slice(i+1))cookies.set(pair.slice(0,i),pair.slice(i+1));else cookies.delete(pair.slice(0,i));}return r;}
function token(h){const m=h.match(/<input[^>]*name="__RequestVerificationToken"[^>]*value="([^"]+)"/);assert.ok(m,'CSRF');return m[1];}
function field(h,name){const m=[...h.matchAll(/<input\b[^>]*>/g)].find(v=>v[0].includes(`name="${name}"`));assert.ok(m,name);return m[0].match(/\bvalue="([^"]*)"/)?.[1]??'';}
async function page(path,params={}){const r=await request(url(path,params));assert.equal(r.status,200,path);return r.text();}
const temp=await mkdtemp(join(tmpdir(),'khatoon-video-test-'));
try{
    const fixture=join(temp,'test.mov'),second=join(temp,'test2.mp4'),long=join(temp,'long.mp4');
    const ffmpeg=process.env.Media__FfmpegPath||'ffmpeg';
    const generate=(output,color,seconds,dimensions='320x240',rate=25)=>execFileSync(ffmpeg,['-hide_banner','-v','error','-f','lavfi','-i',`color=c=${color}:s=${dimensions}:r=${rate}`,'-f','lavfi','-i','anullsrc=r=44100:cl=mono','-t',String(seconds),'-c:v','libx264','-threads','2','-pix_fmt','yuv420p','-c:a','aac','-y',output]);
    generate(fixture,'green',1);generate(second,'blue',2);generate(long,'red',121,'64x64',2);
    const mov=await readFile(fixture),mp4=await readFile(second),tooLong=await readFile(long);
    let r=await request('/admin/media/video/1');assert.equal(r.status,302);
    assert.equal((await request('/admin/media/video-file/'+'a'.repeat(32)+'.mp4')).status,302);
    let h=await page('/account/login');
    assert.equal((await request('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:token(h)})).status,302);
    h=await page('/admin/products/create');const category=h.match(/<select[^>]*name="Input.CategoryIds"[^>]*>[\s\S]*?<option[^>]*value="(\d+)"/);assert.ok(category);
    const created=await request('/admin/products/create',{'Input.PersianName':'CI Video Product','Input.Slug':'ci-video-product','Input.Sku':'CI-VIDEO-SKU','Input.RetailPriceToman':'100','Input.CategoryIds':category[1],__RequestVerificationToken:token(h)});
    assert.equal(created.status,302);assert.match(created.headers.get('location'),/\/admin\/media\/product\/\d+/i);
    async function productRow(){const listing=await page('/admin/products',{q:'CI-VIDEO-SKU'});const m=listing.match(/<tr data-product-id="(\d+)" data-status="([^"]+)">([\s\S]*?)<\/tr>/);assert.ok(m);return {id:m[1],revision:field(m[3],'revision'),token:token(listing)};}
    const productId=(await productRow()).id,path='/admin/media/product/'+productId,postPath='/admin/media/video/'+productId;
    h=await page(path);assert.match(h,/id="card-image"/);assert.match(h,/id="detail-gallery"/);assert.match(h,/id="detail-videos"/);
    async function videos(){const h=await page(path);return [...h.matchAll(/data-video-id="(\d+)"[\s\S]*?<video src="\/admin\/media\/video-file\/([^"]+)" poster="\/admin\/media\/video-file\/([^"]+)"/g)].map(m=>({id:m[1],reference:m[2],poster:m[3]}));}
    async function form({data=null,name='clip.mp4',title='Synthetic clip',order=1,videoId,csrf=true,revision,handler='Save'}={}){
        const h=await page(path),f=new FormData();
        f.set('Input.Revision',revision??field(h,'Input.Revision'));f.set('Input.Title',title);f.set('Input.Order',String(order));
        if(videoId!==undefined)f.set('Input.VideoId',videoId);
        if(data!==null)f.set('Input.File',new Blob([data]),name);if(csrf)f.set('__RequestVerificationToken',token(h));
        return request(url(postPath,{handler}),f);
    }
    assert.equal((await form({data:mp4,csrf:false})).status,400);
    for(const bad of [{data:mp4,name:'clip.exe'},{data:Buffer.from('MZ invalid')},{data:mp4.subarray(0,40)},{data:tooLong},{data:mp4,title:''}]){
        assert.equal((await form(bad)).status,302);assert.equal((await videos()).length,0,'invalid upload never creates a row');
    }
    assert.equal((await form({data:mov,name:'phone.mov',title:'First clip',order:2})).status,302);
    let list=await videos();assert.equal(list.length,1);const original=list[0];
    assert.match(original.reference,/^[a-f0-9]{32}\.mp4$/);assert.match(original.poster,/^[a-f0-9]{32}-poster\.png$/);
    const videoUrl='/media/video/'+original.reference,posterUrl='/media/video/'+original.poster;
    assert.equal((await fetch(base+videoUrl)).status,404,'draft video stays private');
    assert.equal((await fetch(base+posterUrl)).status,404,'draft poster stays private');
    r=await request('/admin/media/video-file/'+original.reference);assert.equal(r.status,200);assert.equal(r.headers.get('content-type'),'video/mp4');
    const encoded=Buffer.from(await r.arrayBuffer());assert.equal(encoded.subarray(4,8).toString(),'ftyp');
    const downloaded=join(temp,'downloaded.mp4');await writeFile(downloaded,encoded);
    const probe=JSON.parse(execFileSync(process.env.Media__FfprobePath||'ffprobe',['-v','error','-show_entries','stream=codec_name,codec_type,width,height:format=duration','-of','json',downloaded],{encoding:'utf8'}));
    assert.equal(probe.streams[0].codec_name,'h264');assert.equal(probe.streams[1].codec_name,'aac');assert.equal(probe.streams[0].width,320);
    assert.ok(Number(probe.format.duration)>=0.9&&Number(probe.format.duration)<1.2);
    r=await request('/admin/media/video-file/'+original.poster);assert.equal(r.status,200);assert.equal(r.headers.get('content-type'),'image/png');
    assert.equal(Buffer.from(await r.arrayBuffer()).subarray(1,4).toString(),'PNG');
    assert.equal((await form({data:mp4,title:'Second clip',order:3})).status,302);
    list=await videos();assert.equal(list.length,2);
    const stale=field(await page(path),'Input.Revision');
    assert.equal((await form({videoId:original.id,data:mp4,title:'Replaced clip',order:1,revision:stale})).status,302);
    assert.equal((await form({videoId:original.id,title:'Stale title',order:0,revision:stale})).status,302);
    list=await videos();assert.equal(list[0].id,original.id);assert.notEqual(list[0].reference,original.reference);
    assert.equal((await request('/admin/media/video-file/'+original.reference)).status,404);
    // Create a separate gallery photograph with a synthetic poster from the generated movie.
    const picture=await readFile(join(process.env.Media__StoragePath,'videos',list[0].poster));
    h=await page(path);const imageForm=new FormData();imageForm.set('Input.Revision',field(h,'Input.Revision'));imageForm.set('Input.Alt','Synthetic photograph');imageForm.set('Input.Order','0');imageForm.set('Input.Featured','false');imageForm.set('Input.File',new Blob([picture]),'photo.png');imageForm.set('__RequestVerificationToken',token(h));
    assert.equal((await request(url(path,{handler:'Save'}),imageForm)).status,302);
    let product=await productRow();assert.equal((await request('/admin/products?handler=Transition',{id:productId,revision:product.revision,action:'publish',__RequestVerificationToken:product.token})).status,302);
    const detail=await (await fetch(base+'/api/catalog/ci-video-product')).json();
    assert.equal(detail.videos.length,2);assert.equal(detail.videos[0].title,'Replaced clip');assert.equal(detail.galleryImages.length,1);assert.equal(detail.cardImage,null);
    const productHtml=await (await fetch(base+'/product/ci-video-product')).text();
    assert.ok(productHtml.includes(detail.galleryImages[0].url));assert.ok(productHtml.includes('data-gallery-video="'+detail.videos[0].url+'"'));assert.ok(productHtml.includes(detail.videos[0].posterUrl));
    assert.ok(!productHtml.includes('<video src='),'photo first; video player is created only on selection');
    const cards=await (await fetch(base+'/products?q=CI-VIDEO-SKU')).text();assert.ok(!cards.includes(detail.videos[0].url));assert.ok(!cards.includes(detail.videos[0].posterUrl));
    assert.equal((await(await fetch(base+'/api/catalog?q=CI-VIDEO-SKU')).json())[0].videos,null);
    // Keep an actual uploaded card thumbnail for the later mixed-media browser layout check.
    h=await page(path);const cardForm=new FormData();cardForm.set('Input.Revision',field(h,'Input.Revision'));cardForm.set('Input.Alt','Synthetic card photo');cardForm.set('Input.Order','0');cardForm.set('Input.Featured','true');cardForm.set('Input.File',new Blob([picture]),'card.png');cardForm.set('__RequestVerificationToken',token(h));
    assert.equal((await request(url(path,{handler:'Save'}),cardForm)).status,302);
    const withCard=await (await fetch(base+'/api/catalog/ci-video-product')).json();assert.ok(withCard.cardImage?.thumbnailUrl);assert.equal((await fetch(base+withCard.cardImage.thumbnailUrl)).status,200);
    r=await fetch(base+detail.videos[0].url,{headers:{Range:'bytes=0-31'}});
    assert.equal(r.status,206,'seek/range supported');assert.equal((await r.arrayBuffer()).byteLength,32);assert.match(r.headers.get('content-range'),/^bytes 0-31\//);
    assert.equal((await fetch(base+detail.videos[0].posterUrl)).status,200);
    assert.equal((await fetch(base+'/media/video/not-a-video.mp4')).status,404);
    assert.equal((await form({videoId:original.id,handler:'Remove'})).status,302);
    assert.equal((await fetch(base+detail.videos[0].url)).status,404);
    product=await productRow();assert.equal((await request('/admin/products?handler=Transition',{id:productId,revision:product.revision,action:'unpublish',__RequestVerificationToken:product.token})).status,302);
    assert.equal((await fetch(base+detail.videos[1].url)).status,404);
    const remaining=await readdir(join(process.env.Media__StoragePath,'videos'));assert.ok(remaining.every(x=>x==='staging'||/^[a-f0-9]{32}(?:\.mp4|-poster\.png)$/.test(x)));
    assert.deepEqual(await readdir(join(process.env.Media__StoragePath,'videos','staging')),[]);
    // Exercise actual client selector script with a small deterministic DOM harness.
    const stage={child:null,querySelector(){return this.child?.tagName==='VIDEO'?this.child:null;},replaceChildren(x){this.child=x;}};
    const element=tag=>({tagName:tag.toUpperCase(),setAttribute(){},play(){this.played=true;return Promise.resolve();},pause(){this.paused=true;},removeAttribute(){},load(){}});
    const button=dataset=>({dataset,pressed:null,addEventListener(_,fn){this.select=fn;},setAttribute(_,v){this.pressed=v;}});
    const photo=button({galleryImage:'/media/photo.webp',galleryAlt:'Photo'}),movie=button({galleryVideo:'/media/video/clip.mp4',galleryPoster:'/media/video/clip.png',galleryAlt:'Clip'});
    const gallery={querySelector:()=>stage,querySelectorAll:()=>[photo,movie]};
    const script=await(await fetch(base+'/product-gallery.js')).text();
    vm.runInNewContext(script,{document:{querySelectorAll:()=>[gallery],createElement:element}});
    assert.equal(stage.child,null);movie.select();const player=stage.child;assert.equal(player.tagName,'VIDEO');assert.equal(player.src,movie.dataset.galleryVideo);assert.ok(player.played);assert.equal(movie.pressed,'true');
    photo.select();assert.equal(stage.child.tagName,'IMG');assert.ok(player.paused);assert.equal(photo.pressed,'true');
    console.log('PASS: 006-E video MP4/MOV decode/transcode, audio, poster, secure admin upload and range delivery, gallery selection, replacement, stale edit, archive and draft visibility');
}finally{await rm(temp,{recursive:true,force:true});}
