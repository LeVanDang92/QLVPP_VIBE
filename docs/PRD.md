# Product requirements — QLVPP

Status: approved implementation baseline v1.0; policy defaults below are design decisions, not statements of existing company policy.

## 1. Purpose and scope
Replace manual stationery ordering, avoid late or missing purchases, reduce stock errors, track receipts/issues, and expose historical prices. One company, multiple departments, central and departmental warehouses. Internal web application; no accounting ledger, bank transfer execution, ERP integration, public registration or multi-tenancy in v1. Vietnamese UI first; English translation-ready.

## 2. Functional requirements
| ID | Feature | Acceptance criteria |
|---|---|---|
| FR-01 | Users, departments, roles | Admin can provision and deactivate users; department data is isolated according to SECURITY.md. |
| FR-02 | Catalog, supplier, warehouse | Authorized staff manage unique codes, units, active status and supplier contacts; referenced records cannot be hard deleted. |
| FR-03 | Monthly ordering cycle | Purchasing opens a period with deadline; staff create/edit draft requests, submit before deadline, see status. |
| FR-04 | Approval | Assigned department manager approves, rejects or returns for correction with reason; every decision is recorded. |
| FR-05 | Consolidation and purchase | Purchasing sees approved unfulfilled lines, reserves available stock, groups shortages by supplier, generates purchase orders and exports vendor list. |
| FR-06 | Quotation and prices | First-time product purchase requires accepted quotation; approved price changes retain history and notify affected departments. |
| FR-07 | Receiving and issuing | Warehouse posts partial receipts and issues; stock updates atomically, no negative stock, duplicate requests cannot double-post. |
| FR-08 | Departmental inventory | Central-to-department transfer posts paired movements; consumption is an issue from departmental warehouse; authorized staff see daily/monthly/yearly opening, receipts, issues and closing balance. |
| FR-09 | Supplier payment | Accountant records invoice, due date and external payment references; reminders for upcoming/overdue balances; no execution of bank payments. |
| FR-10 | Notifications | In-app and email notifications for cycle deadlines, decisions, price changes and payment reminders; retry failed email. |
| FR-11 | Reporting | Filter by date, warehouse, department and product; export authorized results; reconcile closing balance with ledger. |
| FR-12 | Stocktake | Record counted balance, discrepancy and reason; warehouse manager approves adjustments before posting. |

## 3. Business rules
- BR-01: Each department has one active requisition per ordering cycle. Draft quantities are positive in the product base unit; duplicate product lines are merged. Submitted quantities are frozen.
- BR-02: Cycle deadline uses Asia/Ho_Chi_Minh; deadline is exclusive. Purchasing can extend/reopen a cycle with reason and audit. Existing submitted requests remain reviewable after deadline.
- BR-03: One assigned manager approval in v1; no self-approval. Returned requests may be edited and resubmitted before deadline or authorized reopening; rejected requests are terminal. No changes to approved quantities; cancel only before reservation/purchase/issue, otherwise use corrective transactions.
- BR-04: Available stock = on-hand minus active reservations. Purchasing reserves available stock centrally and orders only remaining shortage. Allocation tracks each requisition line; total reserved, issued and open purchase quantities must never exceed demand (avoid counting received/converted allocations twice). Purchase confirmation and reservation changes are serialized per affected demand/stock key.
- BR-05: Confirmed PO price, currency, quantity and supplier are snapshots. A first purchase requires an accepted quotation line; new prices have non-overlapping effective periods. Default currency VND; v1 does not perform currency conversion. Amounts rounded to currency minor unit using midpoint away from zero.
- BR-06: Partial receipts allowed up to remaining confirmed PO quantity; over-receipt blocked. Receipt posts to central warehouse. Allocated received goods become reserved for the linked demand. Department transfer consumes reservation; consumption from departmental warehouse is separate. No negative stock or reservation balance.
- BR-07: Posted documents immutable; reversal is a compensating transaction with reason, reference, authorization and sufficient stock. Do not reverse a receipt if dependent issues/reservations prevent it. A transfer reverses both legs atomically. No backdating before last posted movement for affected stock key in v1.
- BR-08: Invoice must reference a PO and received quantities; sum of invoice quantities cannot exceed received quantity. Partial payments allowed, positive and no more than outstanding invoice. Invoice due date is explicit; record actual external payment reference. Default reminders 7 and 1 days before due date, then daily overdue; configurable.
- BR-09: Notifications generated transactionally for business events; each recipient/event has a deduplication key. Cycle reminders default 7 and 1 days before deadline. Price change alerts go to departments with requests for that product in the last 12 months and purchasing.
- BR-10: Stocktake compares counted to recorded quantity; posting requires no intervening movement (otherwise recount), independent approval and no reduction below reserved stock. All corrections are ledger movements.

## 4. State transitions
| Document | Allowed transitions |
|---|---|
| Cycle | Draft → Open → Closed; Closed → Open (audited) |
| Requisition | Draft → PendingApproval → Approved / Rejected / Returned; Returned → Draft; Draft/Returned/Approved → Cancelled subject to BR-03; Approved → PartiallyFulfilled → Fulfilled (or directly Fulfilled) |
| Quotation | Draft → Submitted → Accepted / Rejected; Draft → Cancelled |
| PurchaseOrder | Draft → Confirmed → PartiallyReceived → Received → Closed; Draft → Cancelled; Confirmed → Cancelled only without receipts and after releasing allocations |
| Receipt / Transfer / Issue | Draft → Posted → Reversed; Draft → Cancelled |
| Invoice | Draft → Approved → PartiallyPaid → Paid; Draft → Cancelled |
| Stocktake | Draft → PendingApproval → Approved → Posted; PendingApproval → Rejected |

```mermaid
flowchart TD
 A[Open cycle] --> B[Department request]
 B --> C{Manager approval}
 C -->|Return| B
 C -->|Reject| X[End]
 C -->|Approve| D[Reserve stock and consolidate shortage]
 D --> E[Quotation / PO]
 E --> F[Receive goods]
 D --> G[Transfer available stock]
 F --> G
 G --> H[Department consumption]
 F --> I[Invoice and payment tracking]
```

## 5. Quality targets and roadmap
Provisional acceptance targets: 50 concurrent active users, p95 list API under 1 s for 100k movements on representative staging data; default page 25, max 100. No lost or duplicate posted stock transactions. Daily backup, RPO 24 h and RTO 4 h targets; validate by restore drill. Keyboard-accessible core flows; server-side authorization for every protected endpoint.

Phases: 0 foundation; 1 identity/security; 2 master data; 3 cycle/requisition/approval; 4 quotation/purchase/allocation; 5 inventory/stocktake; 6 invoice/payment/notifications/reports; 7 deployment readiness. Each phase requires tests and documentation updates.

## 6. Terminology and assumptions
Requisition = department demand, not vendor PO; allocation = assignment of demand to stock or purchase; reservation = held on-hand stock; receipt = supplier delivery; transfer = warehouse-to-warehouse; issue = consumption; stocktake = physical count; invoice = supplier claim; payment = record of external settlement. Defaults above (approval level, reminder days, VND, departmental stock, stocktake and performance targets) are implementation choices under the approved design, configurable where stated; validate with real stakeholders before production. No claim of an existing company policy.
