# ActiveParkWebsite

ActiveParkWebsite is an ASP.NET Core Razor Pages web application for ActivePark airport parking management.

## Features

- Marketing home page with package pricing
- Separate Terms, Privacy, and Refund policy pages
- Support form wired to SMTP settings from `appsettings.json`
- Square Web Payments card form with recurring billing for paid monthly packages

## Configuration

Update `Website/appsettings.json` or environment-specific configuration before running in production:

- `SupportEmail` for SMTP host, sender, recipient, username, and password
- `Square` for base URL, Web Payments SDK URL, application ID, access token, location ID, API version, currency, and subscription plan variation IDs
- `ParkingPackages` for package names, ids, prices, and descriptions

Do not commit real production secrets to a public repository. Prefer user secrets, environment variables, or your hosting provider's secret manager for live credentials.

## Square Recurring Billing

Square is the subscription provider on this branch. The checkout page collects customer name/email and uses Square Web Payments SDK secure card fields to tokenize the card in the browser. The server creates a Square customer, stores the card on file with the Cards API, and starts the recurring subscription with the Subscriptions API. Square handles card-on-file billing, recurring subscription charges, invoices, and receipts.

Required Square settings:

- `Square:BaseUrl`: `https://connect.squareupsandbox.com` for sandbox or `https://connect.squareup.com` for production
- `Square:WebPaymentsSdkUrl`: `https://sandbox.web.squarecdn.com/v1/square.js` for sandbox or `https://web.squarecdn.com/v1/square.js` for production
- `Square:ApplicationId`: matching sandbox or production application ID for Square Web Payments SDK
- `Square:AccessToken`: matching sandbox or production access token
- `Square:LocationId`: matching sandbox or production Square location ID
- `Square:PlanVariationIds:basic`: Square subscription plan variation ID for the Basic monthly package
- `Square:PlanVariationIds:self-park`: Square subscription plan variation ID for the Self Park monthly package
- `Square:PlanVariationIds:valet-park`: Square subscription plan variation ID for the Valet Park monthly package

The configured Square subscription plan variation price should match the related `ParkingPackages` monthly price. The backend passes the matching plan variation ID to Square `CreateSubscription`.

Example environment variables:

```powershell
$env:Square__AccessToken = "<sandbox-or-production-token>"
$env:Square__ApplicationId = "<application-id>"
$env:Square__LocationId = "<location-id>"
$env:Square__PlanVariationIds__basic = "<basic-plan-variation-id>"
$env:Square__PlanVariationIds__self-park = "<self-park-plan-variation-id>"
$env:Square__PlanVariationIds__valet-park = "<valet-park-plan-variation-id>"
```
