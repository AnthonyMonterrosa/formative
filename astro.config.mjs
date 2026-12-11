import { defineConfig } from 'astro/config';
export default defineConfig({output:'static',site:process.env.PUBLIC_SITE_URL || 'https://formative.info',trailingSlash:'always',vite:{server:{proxy:{'/api':'http://127.0.0.1:8080'}}}});
