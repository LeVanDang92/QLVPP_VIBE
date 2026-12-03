# AGENTS.md — QLVPP
Read this file before every coding task. This is an internal office supply application, .NET 11 / Angular 22 / SQL Server, six backend projects, layered modular monolith. English identifiers; Vietnamese UI.

## Context routing
| Task | Read |
|---|---|
| Any change | docs/PROJECT-RULES.md; relevant sections of docs/PRD.md |
| Bootstrap, architecture, refactor | docs/ARCHITECTURE.md, README.md |
| Backend/API | docs/ARCHITECTURE.md, docs/API-CONTRACTS.md, docs/SECURITY.md |
| Database, stock, purchasing, finance | docs/DATA-SCHEMA.md, docs/PRD.md, docs/SECURITY.md |
| Frontend | docs/ARCHITECTURE.md, docs/API-CONTRACTS.md, docs/UI-DESIGN.md, docs/SECURITY.md |
| Auth, permissions, reports/export | docs/SECURITY.md, docs/API-CONTRACTS.md |

## Rules
Do not violate project references; no business logic in controllers, no direct stock balance edits, no trust in client permissions. Preserve history, atomic posting, authorization scopes, CSRF, concurrency and idempotency. Never add secret or paid dependency by default. Do not change approved business/design semantics without approval; defaults in PRD are implementation assumptions to validate before production. Read actual code and manifests before editing. If files disagree, report discrepancy, don't silently reconcile. Keep changes small; don't overwrite user work. No destructive commands, live mail, commit/push/deploy without authorization.

For new or redesigned list actions, open Add, Edit, Delete and Detail in Angular Material dialogs over the list. Keep the list's filters and pagination when the dialog closes. Follow the dialog behavior in docs/UI-DESIGN.md.

## Workflow and checks
Inspect → plan → implement → test → review → update docs. Run the following checks locally.
```powershell
dotnet --info
node --version
npm --version
git --version
dotnet restore OfficeSupplyManagement.slnx --locked-mode
dotnet build OfficeSupplyManagement.slnx --no-restore -warnaserror
dotnet test --solution OfficeSupplyManagement.slnx --no-build
cd src/frontend/office-supply-web
npm ci
npm run build
npm run lint
npm test -- --watch=false
npm run e2e
```
Create scripts consistently during foundation. Report changed files, actual command results, remaining limitations. Definition of Done in PROJECT-RULES. Do not claim tests or implementation exist if not verified. Use one language pack in repository; maintain corresponding translations when distributing docs.
