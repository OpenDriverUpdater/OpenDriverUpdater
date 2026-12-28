# OpenDriverUpdater Web

The public site is built with Astro as a fully pre-rendered static site. The
existing Hono Worker remains responsible for `/api/*`, D1, R2, and admin API
authorization. Cloudflare Workers Static Assets serves Astro's `dist/` output.

## Local development

```powershell
npm install
npm run dev
```

Production build:

```powershell
npm run build
```

## Admin access

The admin Bearer token is intentionally not stored in this repository and must
not be placed in the frontend. Set it as a Cloudflare Worker secret:

```powershell
npx wrangler secret put ADMIN_API_TOKEN
```

The admin page also accepts a Cloudflare Access JWT automatically when the site
is behind the configured Access application. A manually entered Bearer token is
kept only in the current browser session.
