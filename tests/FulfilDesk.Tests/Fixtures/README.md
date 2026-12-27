# Captured contract fixtures

These files were captured on 2026-12-27 from locally running development instances of the sibling services during the live FulfilDesk integration verification. All orders, names, emails, and addresses come from the sibling projects' labelled fictional development seed data; no production or personal data is present.

| File | Captured source | Captured request |
| --- | --- | --- |
| `nexacart-admin-orders-confirmed-page.json` | NexaCart `3c49a8f` dev profile (`http://127.0.0.1:8080`) | `GET /api/v1/admin/orders?status=CONFIRMED&page=0&size=100` |
| `nexacart-admin-orders-processing-page.json` | NexaCart `3c49a8f` dev profile | `GET /api/v1/admin/orders?status=PROCESSING&page=0&size=100` |
| `nexacart-admin-orders-detail.json` | NexaCart `3c49a8f` dev profile | `GET /api/v1/admin/orders/{orderId}` for the order shown in the confirmed page |
| `emplyo-employee-directory.csv` | Emplyo `0bcdc32` Development seed (`http://127.0.0.1:5076`) | Reports → Employee directory export with no filters |

`LiveContractFixtureTests.cs` verifies that FulfilDesk's strict NexaCart client accepts the captured pagination and detail envelopes, and that its Emplyo parser and roster import accept the captured 10-column UTF-8 CSV (BOM, CRLF, 20 fictional employees, 17 Active). These fixtures protect the contract in CI without contacting any service; they are not used by the operational application.
