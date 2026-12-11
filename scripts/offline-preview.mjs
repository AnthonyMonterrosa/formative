// Creates a single-file, network-free review copy from the same generated pages and client code.
// This is not the deployment artifact and cannot submit contact requests or payments.
import {readFile,writeFile,readdir} from 'node:fs/promises';
import {resolve,join,extname} from 'node:path';
import {pages} from '../src/lib/pages.mjs';
const root=resolve('dist'), mime={'.png':'image/png','.webp':'image/webp','.jpg':'image/jpeg','.svg':'image/svg+xml','.mp4':'video/mp4'};
const assets={};for(const name of await readdir(join(root,'media'))){const file=join(root,'media',name);assets['/media/'+name]=`data:${mime[extname(name)]||'application/octet-stream'};base64,${(await readFile(file)).toString('base64')}`;}
const documents={};for(const page of pages)documents[page.path]=await readFile(join(root,page.path,'index.html'),'utf8');
const css=await readFile(join(root,'styles.css'),'utf8');
const commerce=(await readFile(join(root,'commerce.mjs'),'utf8')).replace(/^export\s+/gm,'');
const site=(await readFile(join(root,'site.mjs'),'utf8')).replace(/^import .*;\r?\n/gm,'');
const serialize=value=>JSON.stringify(value).replace(/</g,'\\u003c');
const html=`<!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Formative — Offline website preview</title><style>html,body{height:100%;margin:0;font:13px system-ui,sans-serif;background:#f4f6f8;color:#373f46}body{display:flex;flex-direction:column}.preview-bar{background:#d4e1e5;color:#373f46;border-bottom:1px solid #a8b9c2;padding:8px 15px;display:flex;gap:12px;align-items:center;justify-content:space-between;flex-wrap:wrap}.preview-bar strong{font-size:12px;text-transform:uppercase;letter-spacing:.06em}.preview-bar button{background:none;border:1px solid #869ca7;color:inherit;padding:4px 9px;cursor:pointer}iframe{width:100%;flex:1;min-height:0;border:0;background:#f4f6f8}</style></head><body><div class="preview-bar"><span><strong>Offline preview</strong> · Catalog and cart work locally. No contact requests or payments are sent.</span><button id="reset" type="button">Reset demo cart</button></div><iframe id="site" title="Formative website preview" sandbox="allow-scripts allow-forms allow-popups allow-popups-to-escape-sandbox"></iframe><script>
const documents=${serialize(documents)},assets=${serialize(assets)},css=${serialize(css)},app=${serialize(commerce+'\n'+site)};
const frame=document.getElementById('site');let memory={},session={};try{memory=JSON.parse(localStorage.getItem('formative-offline-cart')||'{}')}catch{};
const valid=path=>Object.prototype.hasOwnProperty.call(documents,path);
function load(){let hash=location.hash.slice(1)||'/';let url;try{url=new URL(hash,'https://formative.preview')}catch{url=new URL('https://formative.preview/')};let path=url.pathname;if(!path.endsWith('/'))path+='/';if(!valid(path))path='/';let html=documents[path].replace('<link rel="stylesheet" href="/styles.css">','<style>'+css+'</style>');
// Replace asset references both in static markup and in the embedded product JSON, so that gallery and cart work offline.
html=html.replace(/\\/media\\/[A-Za-z0-9._-]+/g,match=>assets[match]||match).replace('<script type="module" src="/site.mjs"></'+'script>','');
const boot='(()=>{const config={apiBase:""};const path='+JSON.stringify(path)+',search='+JSON.stringify(url.search)+',mem='+JSON.stringify(memory)+',session='+JSON.stringify(session)+';'+
'const store=(data,kind)=>({getItem:k=>data[k]??null,setItem:(k,v)=>{data[k]=String(v);parent.postMessage({type:"storage",kind,data},"*")},removeItem:k=>{delete data[k];parent.postMessage({type:"storage",kind,data},"*")}});const localStorage=store(mem,"local"),sessionStorage=store(session,"session"),location={pathname:path,search,assign:p=>parent.postMessage({type:"navigate",path:p},"*")},history={replaceState:()=>{}},fetch=async()=>{throw new Error("Offline preview")};'+
'document.addEventListener("click",e=>{const a=e.target.closest("a[href]");if(a&&a.getAttribute("href").startsWith("/")){e.preventDefault();parent.postMessage({type:"navigate",path:a.getAttribute("href")},"*");}else if(a&&a.getAttribute("href").startsWith("mailto:")){e.preventDefault();}});'+app+'\\n})();';
html=html.replace('</body>',()=>'<script>'+boot.replace(/<\\/script/gi,'<\\\\/script')+'</'+'script></body>');frame.srcdoc=html;}
window.addEventListener('message',e=>{if(e.source!==frame.contentWindow||!e.data)return;const msg=e.data;if(msg.type==='navigate'&&typeof msg.path==='string'&&msg.path.startsWith('/')&&!msg.path.startsWith('//')){location.hash=msg.path;return;}if(msg.type==='storage'&&typeof msg.data==='object'){if(msg.kind==='local'){memory=msg.data;try{localStorage.setItem('formative-offline-cart',JSON.stringify(memory))}catch{}}else session=msg.data;}});window.addEventListener('hashchange',load);document.getElementById('reset').addEventListener('click',()=>{memory={};session={};try{localStorage.removeItem('formative-offline-cart')}catch{}load();});load();
</script></body></html>`;
await writeFile(process.argv[2]||resolve('formative-offline-preview.html'),html);console.log('Created offline preview.');
