import {writeFile} from 'node:fs/promises';
export const publicConfig={apiBase:(process.env.PUBLIC_API_BASE_URL||'').replace(/\/$/,'')};
if(process.argv[1] && import.meta.url===new URL(`file://${process.argv[1]}`).href) await writeFile(new URL('../public/site-config.js',import.meta.url),`export const config = ${JSON.stringify(publicConfig)};\n`);
