# Formative storefront

Initial, reviewable storefront for **https://formative.info**. This is a separate project; neither AM Woodworks nor Pocket Shop has been modified. The visual architecture follows the current AM Woodworks home, catalog, navigation and footer; Contact Us mirrors the current Pocket Shop client form's field order, contact-method choices, conditional required fields, success, timeout and error states. Its copy and CSS are Formative-specific. The actual `BusinessCard.webp` is included as the brand reference, and the wordmark is extracted from it.

## Review / run locally

- Open the supplied `formative-preview.html` in a browser for an interactive, entirely offline review. It uses the same generated pages and frontend code with local navigation/storage adapters. It deliberately cannot send real inquiries or payments.
- Or run `npm run dev` from this directory with Node 22+ (Node 24 recommended, as in Render). The dependency-free static renderer generates `dist/` and serves it at `http://localhost:4321`. No install is necessary for this path. `npm run build` generates the production static files; `npm run preview` serves the existing build.
- Astro-compatible entrypoint: `npm install`, then `npm run dev:astro` or `npm run build:astro`. This uses the same page renderer, catalog and client code through `src/pages/[...slug].astro`. The primary build is intentionally dependency-free because npm downloads were unavailable in the authoring environment. Interactive components are browser ES modules, not React islands; this is the principal implementation difference from the other two sites.
- To enable the actual contact API locally, run `docker compose up --build -d`, then `npm run dev`. The development static server proxies `/api/*` to the local ASP.NET Core API on port 8080. Compose uses an isolated local PostgreSQL instance, not the deployed shared database.

## Pages

| Route | Purpose |
|---|---|
| `/` | Home, featured carousel, introduction, Products and Contact Us paths |
| `/products/` | Searchable, filterable, sortable permanent catalog |
| `/products/fluted-wall-organizer/` | Product gallery, color options, quantity, calculated subtotal |
| `/products/fluted-desktop-organizer/` | Product gallery, color and size options, calculated subtotal |
| `/cart/` | Persistent cart, distinct product configurations, quantities, removal, subtotal |
| `/contact/` | Pocket Shop-style form; persists an inquiry in the separate Formative database |
| `/checkout/success/` | Verifies recorded payment status; clears purchased quantities only after payment is confirmed |

All initial products are **unpublished preview records**; example prices, color swatches, size options, and images are not approved production specifications. The photos include design studies supplied from the existing project library; they must be checked against the final manufactured geometry. No fabricated customer reviews, inventory claims, shipping promises or exact final dimensions are presented. Video slots are supported by the gallery, but no product videos were available in the supplied assets.

## Brand palette

Sampled from the latest business card, not the older winter-gray concept:

- Charcoal `#373F46` (logo, primary text)
- Slate blue-gray `#76909C` (accent)
- Pale blue-gray `#D4E1E5` (surfaces)
- Secondary pale gray `#DFE8E9` (surface accent sampled from the card)
- Cool off-white `#F4F6F8` (background)

## Catalog and configuration

`public/data/products.json` is the shared source of truth for frontend and backend. For each product, set a stable `id`, category, name, descriptions, media, `basePriceCents`, approved `published` status, product `taxCode`, and an arbitrary array of option groups. Each value has an ID, label, optional swatch, and integer `priceDeltaCents`. The total is base plus the selected values' deltas, multiplied by quantity. Every configured product is a cart line, and identical configurations merge. Add new groups such as material, size, finish or hardware by editing the catalog, with no checkout schema changes.

Gallery media records use `type: "image"` or `type: "video"`, `src`, `alt`, and `label`; supply a `poster` image for a video (especially if a video is first). Store approved assets under `public/media/`. The home carousel is defined in `src/lib/pages.mjs`. Rebuild both services when changing the catalog to keep authoritative prices synchronized.

## Backend and checkout

`server/Formative.Api/` targets ASP.NET Core 10 and PostgreSQL (Npgsql), like the other sites. The current implementation uses explicit parameterized SQL and an idempotent schema migration rather than the existing sites' EF migration classes. The contact endpoint accepts the same five form fields as the current Pocket Shop UI and only returns 201 after saving the inquiry; it does not send an email or attachment. Staff can read `contact_inquiries` in the database. No admin UI or email-notification workflow is included yet.

The checkout endpoint accepts only product IDs, selected option IDs, quantity and a client-generated idempotency identifier. It validates that each product is published, checks all options and quantity, recalculates prices in integer cents, stores an immutable order snapshot in PostgreSQL, and creates a Stripe-hosted Checkout Session. It passes `automatic_tax[enabled]=true`, exclusive item prices, configured product tax codes, and a Stripe Shipping Rate ID. The initial implementation restricts shipping addresses to the United States and enables card payments; change these only after approving shipping and payment policy. The shipping rate is not assumed or hardcoded. A webhook verifies the signature and timestamp, checks session and subtotal/currency, deduplicates events in a transaction, stores the payment and delivery details, and marks orders paid only when Stripe indicates paid status. Return-page state is not used to authorize fulfillment. Fulfillment should be driven from paid orders in PostgreSQL, with staff review and shipping processes.

### Before enabling checkout

1. Approve the real product media, color choices, prices and tax classifications. Set `published: true` only on items approved for sale, and assign the appropriate Stripe product `taxCode` (a `txcd_...` code). Keep other products unavailable for purchase.
2. Configure Stripe Tax Basic / automatic tax, business address, and applicable registrations in Stripe Dashboard. Stripe calculates applicable taxes based on configured registrations and checkout location; tax registration, remittance, and filing are separate obligations. Do not assume all jurisdictions are collected automatically without configuration.
3. Create the appropriate Stripe shipping rate and set `STRIPE_SHIPPING_RATE_ID`. Confirm destination countries, shipping fees, fulfillment and return policies. Add legal/privacy/return terms and final customer support policy before public launch.
4. Set test-mode `STRIPE_SECRET_KEY`, `STRIPE_WEBHOOK_SECRET`, `STRIPE_SHIPPING_RATE_ID`, and `COMMERCE_ENABLED=true` in the API environment. Run a real Stripe test-mode end-to-end order and verify the database and webhook status. For local testing, use Stripe CLI to forward events to `http://localhost:8080/api/stripe/webhook`; set the signing secret that the CLI provides. Never commit a secret.
5. On the deployed API, add a Stripe webhook destination `https://api.formative.info/api/stripe/webhook`, configured for `checkout.session.completed`, `checkout.session.async_payment_succeeded`, `checkout.session.async_payment_failed`, `checkout.session.expired`. Use the matching destination signing secret. Verify successful and canceled checkout, duplicate delivery, expired sessions, invalid configuration, rate limiting and tax/shipping behavior.
6. After test-mode validation, replace the test keys/rate with approved live settings. Keep `COMMERCE_ENABLED=false` until ready. Verify live DNS, HTTPS, origin allowlist, webhook, tax registrations, shipping, contact storage and order fulfillment.

Stripe documentation: https://docs.stripe.com/api/checkout/sessions/create, https://docs.stripe.com/tax/checkout, https://docs.stripe.com/webhooks/signature, https://docs.stripe.com/checkout/fulfillment.

## GitHub and Render deployment

Create a new private `formative` repository in the same GitHub account/organization, add these source files and commit. Do not commit secrets. `dist/` can be generated by `npm run build` and is not required in git. There is no new repository or DNS configuration from this delivery; the available GitHub connector can read existing repositories but does not expose creation of new repositories, and no authenticated Render/DNS write capability was available.

The Render Blueprint creates a static frontend and a Docker API, using the same Ohio region and comparable API service sizing as AM Woodworks/Pocket Shop. It uses the existing shared PostgreSQL instance in a **separate logical database** `formative`, without provisioning a new paid database instance. Use the same shared instance's administrative connection to create the new logical database and appropriate restricted database role. Provide a connection string targeting `formative`, not the Pocket Shop or AM Woodworks logical databases, as `DATABASE_URL` in the Formative API. The exact role, permission grants and database credentials are deployment-specific; keep them in Render secrets. `preDeployCommand` runs the idempotent initial schema creation. Local Compose has its own standalone DB.

Configure the frontend domain `formative.info` and API `api.formative.info` in Render, follow the DNS instructions at your domain registrar, verify both HTTPS certificates, and ensure frontend `PUBLIC_API_BASE_URL` and backend `STOREFRONT_URL` / `ALLOWED_ORIGINS` are correct. The API health endpoint is `/api/health`.

The project includes `render.yaml`, `compose.yaml`, the Dockerfile, and `.env.example`. The primary static build uses `npm run build`; no npm install is required. The optional Astro build is documented above. Final frontend assets are generated in `dist/`.

## Testing and limitations

- `npm test`: twelve passing Node tests covering integer prices, variant validation, quantity bounds, cart merge, malformed persisted state, search, combined filters, sort, paid-cart reconciliation, page coverage and initial preview protection.
- `npm run build`: seven pages generated; dependency-free renderer verified.
- `node scripts/offline-preview.mjs /path/to/formative-preview.html` generates the single-file review copy; `python tests/browser_preview.py /path/to/formative-preview.html` runs the offline Chromium smoke test (requires Python Playwright and Chromium). Browser test passed for navigation, carousel, search/filter/empty state, photo switching, price updates, cart persistence and quantity edits, checkout guard, preferred contact validation and offline error display. No page-script errors observed.
- Desktop and 390 px mobile layouts were rendered and inspected; no horizontal overflow was found on the home, product listing, product detail and contact pages.
- The authoring environment had no .NET SDK, Docker, Stripe credentials, or npm registry connectivity. Direct localhost browser navigation was restricted, so the browser tests used the network-free preview rather than the deployed site. **The C# code, optional Astro build, real Stripe payments/webhooks, PostgreSQL integration, and Render/DNS deployment have not been executed or validated here.** These are launch gates, not completed deployment work.

### Homepage release carousel

Edit `src/data/home-releases.json` to curate the product IDs and their display order. The product name and cover image are read from `public/data/products.json`, so title or image edits propagate on the next build. An optional `title` overrides the catalog name. The carousel spans the full page width and adjusts its height to the active cover image’s native aspect ratio. Add optional `width` and `height` metadata to new cover images for a stable initial layout; the browser also reads the intrinsic dimensions. An empty list hides the release carousel. The fixed heading is New Releases; product names are the only slide headlines. Purchase availability restrictions remain unchanged.

### V4 homepage and shared footer

Carousel links use identical typography and underline only on hover or keyboard focus. The introduction now emphasizes original and custom products without the former path cards. The shared footer contains only the brand, horizontal Products / Contact Us / Cart navigation, and copyright. The top navigation, product pages, ordering logic, and backend are otherwise unchanged.

### V5 catalog and product pages

The catalog begins directly with search and two filters: category and sorting. Categories are Wall Organizers and Makeup Organizers. Price sorting uses base prices, not option surcharges; colors are chosen on the product page. Catalog tiles retain product names, summaries, color swatches and base prices, with media captions shown only in the gallery. Current products expose only color and quantity; additional option groups remain supported by the shared catalog and checkout. The provisional desktop size choices were removed, so previously saved desktop cart configurations containing size are no longer valid and are discarded by the existing cart validator. Product pages omit promotional labels, redundant configuration headings, and the separate details list. The Contact Us link under the purchase panel uses a text-only hover/focus underline.

No public storefront preview labels remain. The standalone local review file retains its separate offline notice, which is not part of the deployed site. Products still have `published: false` and therefore cannot be checked out; the cart gives a plain availability message instead of a preview label. Do not enable live purchasing until images, prices, configurations, and tax codes are approved. No backend code or deployment settings changed.

V5 verification: 12 Node unit tests, offline browser smoke tests, desktop/mobile screenshots, and no horizontal overflow at 320, 390, 820, and 1440 px. The browser test verifies the category filters, both price sorts, gallery captions, Contact Us link styling and navigation, dynamic pricing, cart persistence and the availability guard.

### V6 product gallery

Removed visible image names beneath the product gallery. Thumbnail accessibility labels, image alt text, gallery navigation and counters remain intact. No other storefront or backend behavior changed.

V6 verification: all 12 unit tests and the offline browser smoke test passed, including gallery navigation without visible captions.
