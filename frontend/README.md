# No.plate frontend (Angular)

Angular 20 dashboard for the SRM Trichy vehicle entry / exit system (standalone components, signals, Chart.js, Lucide icons, SignalR).
It talks only to the .NET API in `../backend`: every filter, sort, search, page and report is computed by the server, and the browser just shows the result.

* Roles: **Admin** (all pages) and **Security** (Live Gate, Vehicles Inside, Unclear Plates, History; must press *Start service* after signing in).
* API reference: [`../docs/backend-api.md`](../docs/backend-api.md) · how the pages use it: [`../docs/frontend-integration-brief.md`](../docs/frontend-integration-brief.md)

## 1. Prerequisites
* Node.js 20+ and npm (`node -v`)
* The backend running on `http://localhost:5080` (see `../backend/README.md`)

## 2. Setup and run
```powershell
cd frontend
npm install
npx ng serve                    # http://localhost:4200
```
`proxy.conf.json` forwards `/api`, `/hubs` (WebSocket) and `/health` to `http://localhost:5080`, so no CORS setup is needed in development. If your API runs on another port, change the targets there.

Development logins: `admin / admin123`, `security / security123`.

## 3. Build and test
```powershell
npx ng build                    # production build into dist/
npx ng build --configuration development
npx ngc -p tsconfig.app.json --noEmit     # fast type-check of code and templates
npx ng test                     # unit tests (Karma)
```
For a production deployment serve `dist/vehicle-anpr-system/browser` from the same host as the API (or behind a reverse proxy that forwards `/api`, `/hubs` and `/health`), because the app calls relative URLs.

## 4. Code map (`src/app`)
| Folder | Purpose |
|---|---|
| `pages/` | One folder per screen: login, overview, live-monitoring, vehicle-management (Vehicles Inside), access-logs (History), alerts (Unclear Plates + Manual Entry/Exit), gates, camera-management, settings |
| `services/anpr-api.service.ts` | The only code that calls the API (one typed method per endpoint) |
| `services/auth.service.ts` | JWT sign-in, session in localStorage, role checks |
| `services/app-store.service.ts` | Shared state: gates, cameras, settings, sidebar counts, start-service flow, toasts, live-push (SignalR) counters |
| `interceptors/auth.interceptor.ts` | Adds the token to API calls, returns to login on 401 |
| `guards/` | Route guards (signed in, admin only) |
| `shared/` | IST date helpers and pipes (`istDateTime`, `istTime`, `istDate`, `minutes`), `secureSrc` image directive (photos need the token), CSV parser |
| `models/` | TypeScript types that mirror the API JSON |
| `components/` | Navbar, sidebar, toast, plate badge, vehicle illustration, stat card |

## 5. Rules for changing the code
* Do not filter, sort or aggregate lists in the browser; add or extend an API query instead.
* Dates arrive as UTC ISO strings; show them with the IST pipes.
* Photos use `<img [secureSrc]="item.imageUrl">`, never a plain `src`.
* Data pages load only when `store.ready()` is true and reload on the matching live counter (`scanTick`, `insideTick`, `unclearTick`).
