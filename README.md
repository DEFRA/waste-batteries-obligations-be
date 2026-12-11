# waste-batteries-obligations-be

API for indicative battery compliance scheme obligations, built on the core delivery C# ASP.NET backend template.

The target data model is the Obligation Calculation page in the [waste-batteries-docs](https://github.com/DEFRA/waste-batteries-docs/blob/main/technology/data-architecture/obligation-calculation/README.md) repository. This page describes what this service implements.

* [Obligation calculations](#obligation-calculations)
* [Submission events](#submission-events)
* [Install MongoDB](#install-mongodb)
* [Inspect MongoDB](#inspect-mongodb)
* [Testing](#testing)
* [Running](#running)
* [Dependabot](#dependabot)


### Obligation calculations

A calculation is one immutable version for a scheme and compliance year. It is stored in the `obligation-calculations` collection. A later calculation is a new document. The previous document keeps its figure. The same write sets that document's `isCurrent` to false and sets `updatedAtUtc`. `version` starts at 1. `supersedesCalculationId` is null on the first version and, on a later version, is the id of the document it replaces. There is no TTL index.

`ObligationCalculation` in configuration supplies the values copied onto each version. `TargetPercentage` is `45.00`, meaning 45%. `WindowYears` is 3, the compliance year and the two preceding years. `DenominatorRule` is `yearsWithData`.

#### Read endpoint

`GET /obligation-calculations` returns the stored calculations for one compliance year. `compliancePeriodYear` is required. `schemeOrgId` is optional. When the scheme is omitted, the response is every scheme for that year. The response is `200 OK` and the body is the calculations. It includes the current version and every earlier version. There is no filter to return only the current version, and the year is a single year rather than a list. A scheme and year with nothing stored is `200` with an empty array.

The route is registered in production. It expects a Defra ID bearer token, like the other routes.

#### Test endpoint

`POST /obligation-calculations` calculates the obligations affected by one scheme and one submission year. Both are required query parameters: `schemeOrgId` and `compliancePeriodYear`. There is no body. The response is `200 OK` and the body is the calculations stored for this call, including `sourceSubmissionIds` on each `placedOnMarketByYear` entry.

The route is a test route. It is not registered when the `ENVIRONMENT` process variable is `prod`. It expects a Defra ID bearer token, like the other routes.

The route records a manual trigger. It reads the scheme's current POM submissions from the submissions API. A submission year can change every compliance year whose window includes it, from that year forward up to the current calendar year. A 2024 submission while the current year is 2026 stores new calculations for 2024, 2025 and 2026, when each of those years has a submission of its own.

A compliance year with no submissions of its own is not stored, even when earlier years in its window have data. The response then omits that year. When the only year in range has no submission of its own, the response is `200` with an empty array. A request with no submissions in range at all is a `400` validation problem.

#### The figure

The compliance year is annualised: its tonnes × 4 ÷ its quarters. An earlier year keeps its tonnes, however many quarters it has. The obligation is the average of those annualised tonnes across the years that have a submission, multiplied by the target percentage. A missing submission year does not count, so if calculating for 2026 but there are only submissions for 2025 and 2026 (2024 has no submissions) the calculation only divides by 2 years rather than 3.

`parameters.windowYearsInConfig` is the configured window, currently 3. `parameters.windowYearsForCalc` is how many years in that window have a submission, and is the number the calculation divides by. It is 3 when every year was filed, and lower when a year is missing.

Stored tonnes have 3 decimal places. A midpoint rounds away from zero, so `1.2345` is stored as `1.235`. The obligation uses the unrounded annualised figures, and the same rounding is applied to the stored obligation.

Two unique indexes cover a calculation. One is `schemeOrgId`, `compliancePeriodYear` and `version`. The other is `schemeOrgId` and `compliancePeriodYear`, partial on `isCurrent: true`, so one current version can use that key. The collection read uses `compliancePeriodYear`, `schemeOrgId`, `version`, `calculatedAtUtc` and `_id`, so a year returns every version. The other indexes are `compliancePeriodYear` where `isCurrent` is true, and a sparse index on `supersedesCalculationId`.


### Submission events

The service reads submission events from `waste_batteries_obligations_pom_submission_evts_queue`, subscribed to the submit topic `waste_batteries_submit_pom_submission_events`. CDP creates `waste_batteries_obligations_pom_submission_evts_queue-deadletter` with the queue.

The body is the submit envelope. `eventId` and `eventType` are required. This service handles `PomSubmissionCreated`, `PomSubmissionAmended` and `PomSubmissionSaved` by calculating from the scheme's current submissions and storing the next version for each compliance year that submission year affects. Each version's trigger is that event's id and correlation id. A second delivery stores another version. The same submissions produce the same figure. Any other event type is acknowledged and dropped. A throw, or a body that is not an envelope, stays on the queue. SQS shows it again after 60 seconds and moves it to the dead-letter queue after 3 receives.

CDP's dashboard for a service with a queue is `waste-batteries-obligations-be (SQS)`. The default dead-letter alert group is `waste-batteries-obligations-be sqs-sns`, and it fires after a dead-letter queue has had messages for 5 minutes. CDP creates that alert only when the service already has default alerting on. This repo does not configure it, and the group has not been confirmed in Grafana. Slack is not set up. The team creates the public alert channels and asks `#cdp-support` to route them.

Redrive from the CDP terminal once the cause is fixed. This is the dev queue. Use that environment's account in the ARN:

```shell
aws sqs start-message-move-task --source-arn arn:aws:sqs:eu-west-2:332499610595:waste_batteries_obligations_pom_submission_evts_queue-deadletter --region eu-west-2
```

Locally, `compose/floci/start.d/10-setup-resources.sh` creates the topic, both queues and the subscription. Start floci and MongoDB, then the Development profile. Only one floci can use port 4566. The profile sets the floci credentials to `test` and points `PomSubmissionEventConsumer` at `http://localhost:4566`. Run the submit service against the same floci. A saved submission is logged here. The line starts with `Read event`, and the calculation is stored. Set `PomSubmissionEventConsumer:Enabled` to false to leave messages on the queue. The submit service README has the commands that count and read the local queue.

`EventConsumerDefault` is the shared timings: wait 20 seconds, up to 10 messages, visibility 60 seconds, and a 5 second pause after a receive error. `PomSubmissionEventConsumer` is this consumer: `Enabled`, `QueueUrl` and `ServiceUrl`. In CDP, `cdp-app-config` sets the queue URL. Leave `ServiceUrl` empty so the task role is used. The consumer is on in dev, test, perf-test, ext-test and prod, and off in infra-dev and management. An enabled consumer whose queue URL is not an absolute http or https URL for this queue stops the process at startup.


### Docker Compose

A Docker Compose template is in [compose.yml](compose.yml).

A local environment with:

- Localstack for AWS services (S3, SQS)
- Redis
- MongoDB
- This service.
- A commented out frontend example.

```bash
docker compose up --build -d
```

A more extensive setup is available in [github.com/DEFRA/cdp-local-environment](https://github.com/DEFRA/cdp-local-environment)

### MongoDB

#### MongoDB via Docker

See above.

```
docker compose up -d --wait mongodb
```

The container starts a single-node replica set named `rs0`. The healthcheck initiates it and waits until the node is primary. `docker compose up` without `--wait` can return before that.

#### MongoDB locally

Alternatively install MongoDB locally as a single-node replica set, matching the Compose service. A calculation save is a multi-document transaction, so a standalone `mongod` rejects it.

- Install [MongoDB](https://www.mongodb.com/docs/manual/tutorial/#installation) on your local machine
- Start MongoDB:

```bash
sudo mongod --replSet rs0 --bind_ip_all --dbpath ~/mongodb-cdp
```

- Initiate the set once. An existing standalone data directory can be initiated the same way:

```javascript
rs.initiate({_id: "rs0", members: [{_id: 0, host: "localhost:27017"}]})
```

Connect with `directConnection=true`. The development and Compose connection strings do. That keeps the driver on the server you named. A client that discovers the set would follow the member host, which inside Compose is not the host published to your machine.

#### Retries

Retryable reads and retryable writes stay at the MongoDB .NET driver default, which is on. The connection strings in this repo do not turn them off. A transient network error on a single-document read or write is retried by the driver. The calculation save runs in one transaction. The driver retries that transaction when the error is labeled `TransientTransactionError`, and when the commit result is labeled `UnknownTransactionCommitResult`. Ids and timestamps are chosen before the transaction starts, so a retry writes the same documents. Duplicate-key conflicts and validation failures are not retried.

#### MongoDB in CDP environments

In CDP environments a MongoDB instance is already set up
and the credentials exposed as environment variables.
That instance is a replica set. The deployed connection string is supplied by the platform. Do not add `directConnection=true` there: the driver should discover the set.


### Inspect MongoDB

To inspect the Database and Collections locally:
```bash
mongosh "mongodb://127.0.0.1:27017/?directConnection=true"
```

You can use the CDP Terminal to access the environments' MongoDB.

### Testing

```bash
dotnet test
```

`dotnet test` runs both suites. The pull request check and the SonarCloud check both use it. The pull request check fails when line coverage of `WasteBatteriesObligationsBe` is below 90%.

`WasteBatteriesObligationsBe.Tests.Common` holds the shared clock and capturing logger used by both suites.

`WasteBatteriesObligationsBe.Tests.Unit` covers validators, configuration gating, handlers, the event consumer, and the obligation calculation service without hosting the API.

`WasteBatteriesObligationsBe.Tests.Integration` hosts the API in process with `WebApplicationFactory`. Example endpoint tests substitute repositories with NSubstitute and do not start MongoDB. Obligation calculation tests start MongoDB with Testcontainers, so Docker must be running. They check versions, decimal tonnes, indexes, and stored-document snapshots, including a missing year and a current year with no submissions.

### Running

When the Batteries services run together locally, each one uses these ports. `dotnet run` binds this API to port 8087.

| Service      | UI   | API  |
| ------------ | ---- | ---- |
| Registration | 3000 | 8085 |
| Submissions  | 3001 | 8086 |
| Obligations  | 3002 | 8087 |
| Admin panel  | 3003 | n/a  |

Run CDP-Deployments application:
```bash
dotnet run --project src/WasteBatteriesObligationsBe --launch-profile Development
```

#### Authorization

The backend requires a bearer token in the `Authorization` header for every endpoint except `/health`, `/openapi/v1.json`, and `/swagger`. The token's issuer selects the validator.

Defra ID uses `Jwt:MetadataAddress` and `Jwt:Audience`. Locally those are the Defra ID stub in `appsettings.Development.json`. Deployed environments set `Jwt__MetadataAddress` and `Jwt__Audience`.

Entra ID is optional. With `Entra:MetadataAddress` and `Entra:Audience` set, a route that calls `RequireAuthorization(AuthPolicies.Entra)` also accepts an Entra access token. That is `GET /obligation-calculations`. An Entra caller must have the `admin` app role (`Entra:RequiredRole`) and `scp` of `Obligations.Read`. An ID token has no `scp` and is refused. Every other route, including one added later and `POST /obligation-calculations`, stays Defra ID. Defra ID callers are not checked for that role or scope. The accepted audience is this app registration: the client id, `api://<client-id>`, or `api://<client-id>/Obligations.Read`. A Microsoft Graph token is a different audience and is rejected. Signing keys are fetched through the CDP proxy when `HTTP_PROXY` is set.

Locally, `appsettings.Development.json` points Entra at the stub `http://localhost:3210/entra` with audience `default`. To check a real defradev access token, add `appsettings.Development.local.json` beside that file. The Development launch profile loads it when the file exists. It is gitignored, and only the `Entra` section is required. Those values replace the stub:

```json
{
  "Entra": {
    "MetadataAddress": "https://login.microsoftonline.com/6f504113-6b64-43f2-ade9-242e05780007/v2.0/.well-known/openid-configuration",
    "Audience": "4fe546c9-6e83-4503-8c5a-3ac7477afd88",
    "RequireHttpsMetadata": true,
    "RequiredRole": "admin"
  }
}
```

`Audience` in that file is the defradev client id. `api://4fe546c9-6e83-4503-8c5a-3ac7477afd88` works as well. Restart the API after adding the file.

Outside Production, Swagger UI is available at `/swagger` and the OpenAPI document is available at `/openapi/v1.json`. Set `Swagger:Enabled` to `true` to turn the explorer on in Production.

Calls to the submissions API use this service's own token, not the caller's Defra ID
token. Set `SubmitApi__BaseUrl` to
`https://waste-batteries-submit-backend.<environment>.cdp-int.defra.cloud`.
The audience is `waste-batteries-submit-backend`. On CDP the token comes from STS
`GetWebIdentityToken` and is cached for at most 15 minutes. Locally `SubmitApi:Mode`
is `Development` and `SubmitApi:DevToken` matches the submissions API.

### SonarCloud

SonarCloud analysis runs from the pull request, publish and publish-hotfix GitHub Action workflows.

To run the same scan locally:

```bash
SONAR_TOKEN=your-token ./sonarCloudLocal.sh
```

The script writes unresolved issues to `sonar-issues.json` and, when `python3`
is available, a copy/paste friendly `sonar-issues.md`.

To match the SonarCloud pull request summary view, pass the pull request key:

```bash
SONAR_TOKEN=your-token SONAR_PULL_REQUEST=1 ./sonarCloudLocal.sh
```

### Security scanning (ZAP)

Every pull request runs a **passive** [OWASP ZAP](https://www.zaproxy.org/)
scan as a `zap` job. The compose API is started from
[compose-github.override-zap.yml](./compose-github.override-zap.yml) and
`/health` is requested through the ZAP proxy so the daemon inspects the
response. There is no Playwright suite in this repo.

The pull request fails if ZAP reports any **High** alerts against this API
(port 8085). The assert script waits until ZAP's passive scan queue is empty
before it reads those alerts. Medium and Low findings stay in the report;
they do not fail the check. An empty scan (ZAP recorded no traffic on 8085)
also fails.

The HTML and JSON reports are uploaded as the `zap-test-report` artefact and
linked from a comment on the pull request.

ZAP is CI/test-only — it does not change app configuration.

To run the same scan locally:

```bash
docker compose -f compose.yml -f compose-github.override-zap.yml \
  up -d --wait floci mongodb your-backend
docker compose -f compose.yml -f compose-github.override-zap.yml up -d zap
# wait until http://127.0.0.1:8080 and http://localhost:8085/health answer
curl -fsS -x http://127.0.0.1:8080 http://localhost:8085/health
bash scripts/zap-assert.sh
docker compose -f compose.yml -f compose-github.override-zap.yml down
```

On PowerShell, `curl` is an alias for `Invoke-WebRequest` and does not accept
`-x`. After the same `docker compose` commands above, use `curl.exe` for the
proxied health check and `scripts/zap-assert.ps1` in place of the bash script.
Always `down` the overlay stack afterwards, including when the scan fails.

```powershell
curl.exe -fsS -x http://127.0.0.1:8080 http://localhost:8085/health
.\scripts\zap-assert.ps1
docker compose -f compose.yml -f compose-github.override-zap.yml down
```

### Dependabot

We have added an example dependabot configuration file to the repository. You can enable it by renaming
the [.github/example.dependabot.yml](.github/example.dependabot.yml) to `.github/dependabot.yml`


### About the licence

The Open Government Licence (OGL) was developed by the Controller of Her Majesty's Stationery Office (HMSO) to enable
information providers in the public sector to license the use and re-use of their information under a common open
licence.

It is designed to encourage use and re-use of information freely and flexibly, with only a few conditions.
