import { defineConfig } from 'astro/config';

// This is a fully pre-rendered site. The existing Hono Worker keeps serving
// /api/* while Workers Static Assets serves Astro's dist/ output.
export default defineConfig({
  output: 'static',
  build: {
    format: 'directory',
  },
});
