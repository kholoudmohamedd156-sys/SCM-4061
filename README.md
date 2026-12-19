# SCM-4061 - Retail: Order / Inventory

| Item | Value |
|---|---|
| Assignment number (N) | **4061** |
| Project | Retail: Order (Service A) / Inventory (Service B) |
| Initial capacities | `4061-R1` = **4081**, `4061-R2` = **4086**, `4061-R3` = **4091** |
| Business rule | Resource 1 (`4061-R1`) must always retain at least **2** units |
| Namespace | `scm-4061` |
| Images | `scm-order-4061:<tag>`, `scm-inventory-4061:<tag>` |
| Assignment config | `assignment-config.json` |

## Architecture

* **OrderService** (`OrderService/OrderService`) owns the orders. It exposes REST, SOAP (`/soap/availability`) and WebSocket (`/ws`) on port **5001** and calls the Inventory service over gRPC for every availability read or change.
* **InventoryService** (`OrderService/InventoryService`) owns the capacity and exposes gRPC (h2c) on port **5002**. Data is kept in memory; the `Reset` RPC restores the seed data (REST: `POST /api/admin/reset`, admin only).
* In Kubernetes both services are `ClusterIP` only. The gRPC service is never published; SOAP and REST are reached with `kubectl port-forward`.

Contracts:

| Contract | File |
|---|---|
| gRPC (proto3) | `OrderService/InventoryService/Protos/inventory.proto` (copy in `OrderService/OrderService/Protos/`) |
| SOAP 1.1 WSDL | `soap/availability.wsdl` (live: `http://localhost:5001/soap/availability?wsdl`) |
| OpenAPI + examples | `OrderService/OrderService/wwwroot/openapi.yaml`, Swagger UI at `/` |
| SOAP sample requests | `soap/request-valid.xml`, `soap/request-invalid.xml` |

## Dependency versions

.NET 10 SDK, ASP.NET Core 10, CoreWCF.Http / CoreWCF.Primitives 1.9.2, Grpc.Net.Client 2.85.0, Grpc.AspNetCore 2.64.0, Google.Protobuf 3.37.0, Grpc.Tools 2.86.0, Microsoft.AspNetCore.Authentication.JwtBearer 10.0.10, Microsoft.AspNetCore.OpenApi 10.0.10, Swagger UI 5.17.14 (cdnjs). Docker Desktop, kind v0.33.0 (node image v1.37.0), kubectl, Windows PowerShell 5.1.

## Sources of external code

ASP.NET Core and gRPC project templates, CoreWCF documentation samples, Swagger UI (loaded from cdnjs). Parts of the code, scripts and documentation were written with the help of an AI assistant (Claude) and then reviewed and tested by the author.

## Security and secrets

* REST and the WebSocket handshake need a signed JWT (HS256). The service validates signature, expiry, issuer (`scm-4061-auth`) and audience (`scm-4061-api`). Roles come from the `role` claim.
* `PUT`, `DELETE` and `/api/admin/reset` need role `admin`; a valid non-admin token gets **403**, a missing or invalid token gets **401**.
* The signing key is **not in Git**. It is supplied at run time as the environment variable `Jwt__Key` (at least 32 characters): `-e Jwt__Key=...` for Docker, and a Kubernetes Secret (`scm-jwt`, created by the pipeline from `$env:Jwt__Key`) for the cluster. `k8s/secret.example.yaml` is only a template.
* Only dummy accounts and data are used. HTTP, ws and h2c are used only in the isolated local environment.

Token generation (dummy accounts):
```powershell
$env:Jwt__Key = "<at least 32 characters>"
.\scripts\New-Token.ps1 -Role admin
.\scripts\New-Token.ps1 -Role user
.\scripts\New-Token.ps1 -Role admin -Expired        # also: -WrongAudience, -BadSignature, -Issuer evil
```

## Run with Docker (Task 6a)

```powershell
docker build -t scm-inventory-4061:1.0 OrderService/InventoryService
docker build -t scm-order-4061:1.0 OrderService/OrderService
docker network create scm-4061-net
docker run -d --name inventory-service --network scm-4061-net scm-inventory-4061:1.0
docker run -d --name order-service --network scm-4061-net -p 5001:5001 `
  -e Inventory__GrpcUrl=http://inventory-service:5002 -e Jwt__Key=$env:Jwt__Key scm-order-4061:1.0
```
Interservice check: create an order (see below); the reservation is made by the Inventory service over gRPC. Log: `logs/task6a-docker.txt`.

## Deploy to Kubernetes with kind (Task 6b)

```powershell
kind create cluster --name scm-4061
kind load docker-image scm-order-4061:1.0 scm-inventory-4061:1.0 --name scm-4061
kubectl apply -f k8s/namespace.yaml
kubectl -n scm-4061 create secret generic scm-jwt --from-literal=Jwt__Key="$env:Jwt__Key"
kubectl apply -f k8s/inventory.yaml -f k8s/order.yaml
kubectl -n scm-4061 get pods,svc
kubectl -n scm-4061 port-forward svc/order-service 5101:5001
```
The Order Deployment gets the Inventory address from the environment variable `Inventory__GrpcUrl` (`http://inventory-service.scm-4061.svc.cluster.local:5002`) and the JWT key from the Secret.

Rolling update and pod replacement (log: `logs/task6b-k8s.txt`):
```powershell
docker tag scm-order-4061:1.0 scm-order-4061:1.1
kind load docker-image scm-order-4061:1.1 --name scm-4061
kubectl -n scm-4061 set image deployment/order-service order-service=scm-order-4061:1.1
kubectl -n scm-4061 rollout status deployment/order-service
kubectl -n scm-4061 delete pod -l app=order-service     # Kubernetes creates a new pod
```
State is in memory, so after replacing only one pod call `POST /api/admin/reset` to bring both services back in sync.

## CI/CD pipeline (Task 6c)

```powershell
Set-ExecutionPolicy -Scope Process Bypass
$env:Jwt__Key = "<at least 32 characters>"
.\scripts\pipeline.ps1          # manual trigger, works on the last Git commit
```
Stages: source (commit id) -> build both images tagged with the commit -> start them in temporary containers -> run `scripts/run-tests.ps1` and `scripts/grpc-failure-test.ps1` -> only if green: `kind load` -> `kubectl apply` + `set image` + `rollout status` -> smoke test through the cluster. The pipeline stops at the first failing stage and prints `PIPELINE FAILED in stage ...`. Execution logs: `logs/pipeline-*.txt`.

## API usage

```powershell
$token = .\scripts\New-Token.ps1 -Role admin
curl.exe -s -X POST http://localhost:5001/api/admin/reset -H "Authorization: Bearer $token"
curl.exe -s -i -X POST http://localhost:5001/api/orders -H "Authorization: Bearer $token" -H "Content-Type: application/json" -d "@tests/order-ok.json"
curl.exe -s http://localhost:5001/api/orders/1 -H "Authorization: Bearer $token"
curl.exe -s -X PUT http://localhost:5001/api/orders/1 -H "Authorization: Bearer $token" -H "Content-Type: application/json" -d "@tests/update-5.json"
curl.exe -s -X DELETE http://localhost:5001/api/orders/1 -H "Authorization: Bearer $token"
```
Status codes: 201 / 200 / 204 success, 400 validation, 401 token problem, 403 not admin, 404 not found, 409 insufficient capacity, business rule or already cancelled, 503 inventory service unavailable (nothing is changed).

SOAP (read-only availability through gRPC): send `soap/request-valid.xml` / `soap/request-invalid.xml` to `http://localhost:5001/soap/availability` with header `SOAPAction: "http://scm4061/availability/IAvailabilityService/GetAvailability"`. Responses: `logs/soap-valid-response.xml`, `logs/soap-fault-response.xml`.

WebSocket console client (keeps one connection open and prints events):
```powershell
$env:WS_TOKEN = .\scripts\New-Token.ps1 -Role user
dotnet run --project clients\WsClient -- 4061-R1 ws://localhost:5001/ws
```
Subscribe message: `{"action":"subscribe","resourceId":"4061-R1"}`. Event: `{"type":"event","transactionId":"1","resourceId":"4061-R1","eventType":"OrderCreated","remaining":4078}`.

## Tests (Task 7)

```powershell
.\scripts\run-tests.ps1 -BaseUrl http://localhost:5001      # 49 checks
.\scripts\grpc-failure-test.ps1 -BaseUrl http://localhost:5001 -InventoryContainer inventory-service
```
Covered: REST CRUD, validation, business-rule boundary (4079 accepted, 4080 rejected, also on PUT), insufficient capacity, duplicate cancel (no double release), gRPC failure (503, nothing created, recovery), SOAP response and fault, WebSocket handshake rejection, acknowledgement, error and Created/Updated/Cancelled events, JWT rejection (missing, bad signature, expired, wrong audience, wrong issuer), 403 for non-admin, and unchanged state after every failure. Results: `logs/task7-tests.txt`.

## Evidence

| Evidence | Location |
|---|---|
| Docker run and interservice call | `logs/task6a-docker.txt` |
| Kubernetes deploy, rolling update, pod replacement | `logs/task6b-k8s.txt` |
| Pipeline execution | `logs/pipeline-*.txt` |
| Test results | `logs/task7-tests.txt` |
| SOAP response and fault | `logs/soap-valid-response.xml`, `logs/soap-fault-response.xml` |
| Swagger / WebSocket / 403 screenshots | `evidence/` |
