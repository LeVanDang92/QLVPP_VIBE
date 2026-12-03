# UI design
Optional as a standalone document; follow this baseline before frontend implementation. Internal desktop-first administration interface, responsive for tablets and phones; Vietnamese default, English translation-ready. Use Angular Material 22 and CSS custom properties; no custom UI framework.

## Design tokens
Primary #1D4ED8, background #F8FAFC, surface #FFFFFF, text #0F172A, secondary text #475569, border #CBD5E1; success #166534, warning #92400E, danger #B91C1C. Status always text + icon/color, not color alone. Font system sans-serif supporting Vietnamese (Segoe UI on Windows); base 14px, page heading 24px, section 18px; spacing 4/8/12/16/24/32px, radius 6/8px, subdued elevation. Minimum target 24x24 CSS px, prefer 44px for touch; WCAG 2.2 AA contrast/focus, keyboard navigation. Verify actual color combinations.

## Layout and navigation
Desktop sidebar 248px, header 64px with user menu, notification badge, breadcrumb/page title; main max width flexible, padding 24px. Below 1024px collapsible sidebar, below 640px drawer, stacked form fields, table horizontal scroll with clear labels. Login standalone, session expiry returns to login with safe return URL. Dashboard cards: pending approvals, open cycle deadline, low stock, open POs, upcoming payment (each only with permission). Navigation groups: Dashboard, Requests, Purchasing, Inventory, Finance, Reports, Administration; notifications in header. Build menus from permission pairs; no role-name-only checks.

The current workspace implements the 248px sidebar, the 64px breadcrumb and account header, and an on-demand navigation drawer below 1024px. Sign-in and recovery have a standalone layout. Overview cards link to live modules according to the current user's permissions. Operational metrics, notifications, and links to future modules remain in their planned scope.

Workspace pages and tables fill the available content column on wide screens. List filters use same-size outlined controls for text, selections and dates. The filters wrap as space decreases and stack on phones. Requisition and order-cycle tables scroll within their own region on narrow screens. These lists show a single status message when empty and display pagination when another page can be reached.

## Screen inventory
| Module | Screens |
|---|---|
| Authentication | Login, forgot/reset/change password, profile |
| Administration | Users, roles/permissions, departments/employees, warehouses, audit |
| Catalog | Products, categories, units, suppliers, price history |
| Requests | Cycle management, my requests, create/edit/detail, approval queue, decision timeline |
| Purchasing | Shortage consolidation, quotations, PO list/editor/detail, vendor export |
| Inventory | Balance, movement history, receipt/transfer/issue/stocktake list + draft/detail, reversal dialog |
| Finance | Invoice list/editor/detail, payment recording, due/overdue |
| Reports | Inventory/consumption/purchasing/payments with period/scope filters |
| Notifications | Inbox, unread indicator, resource links |

## Reusable patterns

New or redesigned list actions open Add and Edit forms, read-only Detail, and Delete confirmation in Angular Material dialogs over the list. Preserve filters and pagination on close. After a successful change, refresh the list with the current filters and keep the current page when it still exists. Return keyboard focus to the triggering control or a nearby list control if the original row is gone. Offer Delete only where the approved workflow permits it.

The existing catalog, supplier, warehouse, request, purchasing and administration lists now host routed dialogs. Direct document links and browser history open the same dialog with the list beneath it. Escape and the close button use the route's unsaved-change guard when the form defines one. Draft purchase orders opened from consolidation keep the demand list beneath the dialog.

List page: title + primary create action, filter/search bar, table with stable columns, server pagination, status chip, row actions, export only if authorized. Search debounce ~300ms, cancel stale requests. Form: grouped fields, inline error after touched/submitted, required marks, unsaved-change guard, item rows with product lookup and decimal quantity. Detail: read-only summary, line items, timeline, contextual actions by state and permission. Approve/reject/return/post/reverse dialogs show document number and consequences; required reasons from PRD. Disable double submission; idempotency key reused for retry of same payload, new key on changed intent. On 412 offer reload and compare, never overwrite silently; 409 show business error; 401 route login; 403/404 show safe message. Skeleton/loading, clear empty state, retryable error, toast success and inline failure; announce to screen reader. Format dates dd/MM/yyyy, VND vi-VN, decimal input localized but serialize per API; never compute authoritative totals client-side. Mask prices if no permission. UI visibility is not security enforcement.

## Order cycles

Display the deadline in Vietnam time and show an advisory deadline indicator on Open rows. Draft managers can edit the code and deadline or open the cycle. Open cycles offer close and extend actions. Closed cycles offer reopen. Deadline forms accept Vietnam-local date and time and preserve up to seven fractional digits during editing. Close asks for confirmation and allows an optional reason. Reopen and extend require a new deadline and reason. A stale response preserves typed values while the user compares the current version. After a successful action, reload the current detail so a replay displays the latest state.

## Requisition drafts

The requisition list defaults to My Requests for requesters and exposes the broader list where the user has department-wide or organization-wide access. Filters include number, cycle and status. The form uses paged cycle and product selectors, shows the fixed department, and accepts Vietnamese decimal input. Users can keep or remove unchanged lines whose product or unit became inactive or whose base unit changed. When a save returns 412, the form preserves entered values while showing the latest saved version for comparison.

## Submit for approval

Open the confirmation from saved Draft detail. Show the requisition number, department, cycle and saved line count, with the latest available cycle deadline in Vietnam time. The optional reason uses a 1,000-character limit. A stale ETag reloads detail and requires confirmation again. A retry of an uncertain response keeps the same intent key. PendingApproval detail is read-only and shows the Vietnam submission time and assigned account ID.

## Approval queue and decisions

Open My Pending Approvals from Requisitions to search, filter by cycle and page through assigned work. The detail screen preserves submitted quantities and shows persisted approval history. Decision dialogs show the consequences and require a reason for reject and return. A stale response reloads the document for another explicit decision. After success, the completed request is absent when reopening the queue.

## Correcting returned requests

Show the latest return reason and the current Vietnam-time cycle deadline when available. An eligible requester confirms reopening, then uses the existing draft form. The corrected draft presents Submit Again. Load current detail after a successful replay before navigating to the editor. The timeline keeps submission, return and reopening entries and displays the current document separately.

## Cancelling a requisition

Eligible owners can open Cancel Requisition from detail. Confirmation shows the number, requires a reason and explains that the document cannot be restored. Dismissing the dialog with Escape returns focus to the action button. A stale version reloads detail and requires confirmation again. A retry of an uncertain response keeps the intent key. Cancelled detail is read-only and uses the persisted history for the reason.

## Stock balances and movement history (S4.4)

Show Inventory navigation and allow the routes when the session has a supported `inventory.view` scope. Use paged warehouse and product pickers populated from the inventory scope. Display on hand, reserved and available in the balance table. Show movement type, signed quantity, Vietnam time, source type and the authorized original movement ID in history. Label the end date as exclusive. Show the current product unit and identify inactive warehouses or products. Include loading, empty, access denied, recoverable error and retry states. Both screens are read only.

## Consolidation workspace (S4.8)

The Purchasing workspace shows approved demand, scoped searchable selectors and paged reservation history. The grid distinguishes shortage, active holding and fulfilled quantities. The reserve dialog shows central availability and validates exact decimal input. The release dialog confirms the full unconsumed holding with a reason. Reuse a frozen intent after an uncertain response. A stale version requires current history and a new confirmation. Refresh the list, selected demand, reservation history and availability after a successful mutation. Present read failures separately from a confirmed mutation.

## Quotation and supplier price screens (S5.4)

- The purchasing menu links to `/purchasing/quotations`. The list keeps the API's default order and supports supplier, product, status, search and validity-date filters. Drafts have separate create and edit routes. The detail shows stored lines, status, creation and update times. The API supplies no transition timeline.
- The lifecycle dialogs show the quotation number and consequences. Accept makes the quotation eligible as a source for a separate price command. A stale draft or action requires explicit reload and comparison before another attempt.
- `/catalog/supplier-prices` offers full history or a server-side as-of filter. The status column describes whether a row is effective today in Vietnam. Source identifiers and the quote picker require quotation and price access. Supplier and product selectors use the existing directory permissions.
- The create-price dialog uses a server-side preview for the proposed business date when permitted. Retries retain the original POST intent. A failed refresh after a successful write offers a read-only retry.

## Purchasing workspace and purchase order screens (S5.9)

- Purchasing users can select individual approved shortages across pages in the consolidation workspace. Refresh rechecks the selected lines, marks unavailable demand, and preserves reservation actions. Covered demand and fulfilled quantity are shown independently.
- The editor groups selected demand by the chosen active supplier and VND at the authorized active central warehouse. It uses exact decimal strings, checks the available shortage where the API supplies it, and sends each supplier group as a separate draft with its own intent key. Successful groups stay visible as links. A retry sends unresolved or corrected groups only.
- The list at `/purchasing/purchase-orders` supports the approved server filters and default ordering. Detail shows persisted prices and allocation counters when permitted. Cancelled orders retain allocation history. The editor preserves form values while comparing a stale version. Confirmation and cancellation use separate dialogs and then fetch current detail. A failed refresh offers a read-only retry.

The PO detail includes a vendor CSV download for eligible ordered states and the approved combination of All grants for PO read, PO management and price read. The browser shows progress, supports stopping a pending read and obtains the complete file from the API. Server conflicts appear in the detail without initiating a download.

## Wireframe (conceptual)
```text
┌──────────┬──────────────────────────────────────┐
│ Sidebar  │ Header: breadcrumb / alerts / user   │
│ Requests ├──────────────────────────────────────┤
│ Purchase │ Requisitions             [+ Create] │
│ Inventory│ [Period] [Status] [Search] [Export]  │
│ Reports  │ Number | Dept | Date | Status | ⋮   │
│ Admin    │ ...                                  │
│          │                 Page 1 / 10          │
└──────────┴──────────────────────────────────────┘
```
