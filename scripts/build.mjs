import {cp,mkdir,rm,writeFile} from 'node:fs/promises';
import {resolve,join} from 'node:path';
import {pages,document} from '../src/lib/pages.mjs';
import {publicConfig} from './config.mjs';
const dist=resolve('dist');await rm(dist,{recursive:true,force:true});await cp(resolve('public'),dist,{recursive:true});for(const page of pages){const dir=join(dist,page.path);await mkdir(dir,{recursive:true});await writeFile(join(dir,'index.html'),document(page));}
await writeFile(join(dist,'site-config.js'),`export const config = ${JSON.stringify(publicConfig)};\n`);console.log(`Built ${pages.length} pages in dist/`);
