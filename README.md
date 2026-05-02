# ActiveParkWebsite

ActiveParkWebsite is an ASP.NET Core Razor Pages web application for ActivePark airport parking management.

## Features

- Marketing home page with package pricing
- Separate Terms, Privacy, and Refund policy pages
- Support form wired to SMTP settings from `appsettings.json`
- PayPal sandbox checkout for paid packages

## Configuration

Update `WebApplication1/appsettings.json` or environment-specific configuration before running in production:

- `SupportEmail` for SMTP host, sender, recipient, username, and password
- `PayPal` for sandbox client id, client secret, base URL, and currency
- `ParkingPackages` for package names, ids, prices, and descriptions

Do not commit real production secrets to a public repository. Prefer user secrets or environment variables for live credentials.
