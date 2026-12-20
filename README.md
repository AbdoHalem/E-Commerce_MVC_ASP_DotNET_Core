# Halem Store – ASP.NET Core MVC E-Commerce Platform 🛒

[![.NET Build & Test CI](https://github.com/AbdoHalem/E-Commerce_MVC_ASP_DOTNET_Core/actions/workflows/dotnet-ci.yml/badge.svg)](https://github.com/AbdoHalem/E-Commerce_MVC_ASP_DOTNET_Core/actions/workflows/dotnet-ci.yml)

**Live Demo:** [https://halemstore.runasp.net/](https://halemstore.runasp.net/)
**Repository:** [https://github.com/AbdoHalem/E-Commerce_MVC_ASP_DOTNET_Core](https://github.com/AbdoHalem/E-Commerce_MVC_ASP_DOTNET_Core)

## Transactional checkout

**Stripe Test Mode** simulates card payments. A customer can close the browser after paying, two shoppers can compete for the last item, and Stripe can deliver the same event more than once. Halem Store reserves stock before redirecting and confirms an order only when a signed payment event matches the stored EGP amount and currency.

```mermaid
sequenceDiagram
    participant B as Customer
    participant A as MVC and order service
    participant D as SQL Server
    participant S as Stripe Checkout
    B->>A: Submit saved address and checkout request ID
    A->>D: Check owner, read prices, reserve stock, save order and attempt
    D-->>A: Commit with row version checks
    A->>S: Create card session with persisted idempotency key
    S-->>A: Session ID and hosted URL
    A-->>B: Redirect to Stripe Test Mode
    S->>A: Signed event at POST /webhooks/stripe
    A->>A: Verify raw request body
    A->>D: Claim unique event ID in a transaction
    alt Paid and totals match
        A->>D: Move reserved order to Processing
    else Failure or expiration
        A->>D: Cancel and restore reserved stock once
    else Mismatch or payment after release
        A->>D: Flag for review and block fulfillment
    end
    D-->>A: Commit receipt and state together
    A-->>S: HTTP 200 including duplicate deliveries
    B->>A: View own order status
```

### Responsibilities and recovery

- `IOrderPaymentService` orchestrates checkout, ownership checks and inventory changes. `PaymentRules` controls transitions. Customers can cancel their own pending or awaiting-payment orders and request a full refund while processing. Admins can approve, reject or refund orders under payment review. They can also cancel unpaid orders, refund or ship processing orders and mark shipments delivered.
- `IPaymentGatewayService` isolates session creation, payment lookup, full refunds and signature verification in `StripeGateway`. The domain uses provider-neutral notifications. Only authorized order actions can initiate refunds. A processing order with a payment intent enters `RefundPending` before calling Stripe. Shipping stays blocked until confirmation. Admins can retry using the same refund idempotency key. Orders without an intent are updated locally.
- `IWebhookEventStore` commits the unique receipt, payload hash and business changes together. Invalid signatures receive HTTP 400 before persistence. A browser redirect only displays the order.
- A retry of the same form within 25 minutes reuses the stored attempt. Sessions expire after one hour. The cleanup worker checks every five minutes for unlinked reservations older than 75 minutes. Linked sessions rely on webhook delivery or an authorized cancellation. Returning from Checkout without paying leaves the reservation active until cancellation or expiry.
- A failed card attempt releases inventory. After cancellation, a late payment sets the payment attempt to `Review` and leaves the order cancelled. Reconcile the charge in Stripe without releasing stock again. Full refunds restore unshipped inventory once. Partial refunds and mismatches require reconciliation. Inspect `PaymentAttempts` and `WebhookEvents` alongside the Stripe test Dashboard using the order, intent, session and event IDs in logs. Check stock and payment history before resolving a review. Resend missed events from Stripe.
- `GET /health` reports application liveness. It does not probe Stripe or SQL Server.

## Overview

**Halem Store** is a production-hardened full-stack E-Commerce web application built with **ASP.NET Core 8 MVC** and **Entity Framework Core**. Originally initiated during the Information Technology Institute (ITI) track, the platform was upgraded with enterprise security headers, optimistic concurrency control, cloud media storage via **Cloudinary CDN**, an automated test suite, and a **GitHub Actions CI/CD pipeline**.

The solution follows a clean multi-project architecture separating the **Web Presentation Layer** (`ECommerce_WebSite`), the **Data Access Layer** (`Entities`), and the **Automated Test Suite** (`ECommerce_WebSite.Tests`).

---

## Features

### Customer Features
* Browse products with **category filtering**, **name search**, **sorting**, and **pagination**
* Persistent **shopping cart** with real-time stock validation
* Multi-step **checkout flow** with saved shipping address management
* **Order history** tracking and detailed order breakdowns
* User **registration, login, and account lockout protection** via ASP.NET Core Identity

### Admin Features
* Role-protected **Admin Area** (`[Authorize(Roles = "Admin")]`)
* **Product Management (CRUD)** with **Cloudinary CDN** image upload and validation
* **Category Management (CRUD)** supporting hierarchical sub-categories
* **Order Management** with status lifecycle updates and **automatic stock restoration** upon cancellation

---

## Architecture, Security & Design Patterns

### Generic Repository & Unit of Work
* **`IEntityRepo<T>` & `EntityRepo<T>`:** Encapsulates reusable async CRUD operations, `AsNoTracking` read optimization, eager loading (`Include`), and composable `IQueryable` filtering.
* **`IUnitOfWork` & `UnitOfWork`:** Coordinates multiple repository operations under explicit database transactions (`BeginTransactionAsync`), ensuring atomic checkout and stock deduction.

### Production Hardening & Data Integrity
* **Optimistic Concurrency Control:** Uses `[Timestamp]` (`RowVersion`) on `Product` entities to prevent race conditions and overselling during concurrent checkouts.
* **Defense-in-Depth Security Headers:** Custom middleware enforcing `Content-Security-Policy` (CSP), `X-Frame-Options: DENY`, `X-Content-Type-Options: nosniff`, `Referrer-Policy`, `Permissions-Policy`, `HSTS`, and hiding Kestrel server headers.
* **CSRF & Cookie Hardening:** Global `AutoValidateAntiforgeryTokenAttribute` on state-changing requests, hardened `HttpOnly` / `SameSite=Lax` session cookies, and strict password/lockout policies.
* **Cloud Media Pipeline:** Decoupled `IImageStorageService` backed by **Cloudinary** with strict file-signature/extension/size validation.

---

## Automated Testing & CI/CD

Verified with `dotnet test` on .NET 8. **120 passed, 0 failed, 0 skipped.** Payment tests exercise server pricing, ownership, stock contention, retry recovery, signed HTTP retries, concurrent delivery, customer cancellation, review reasons, admin status badges, refund retries, stock restoration, mismatches and out-of-order events. They use SQLite, local signing and a mocked outbound gateway. No Stripe account is required for tests.

The automated suite (`ECommerce_WebSite.Tests`) is executed automatically on every push and pull request to `main` via **GitHub Actions** (`.github/workflows/dotnet-ci.yml`):

* **Unit Tests (xUnit, Moq, FluentAssertions):** Covers `ImageUploadValidator` rules and controller actions (`CartController`, `OrderController`, `AddressController`, and Admin controllers) including edge cases and stock validation.
* **Repository & Transaction Integration Tests (SQLite In-Memory):** Tests `EntityRepo` and `UnitOfWork` against a real relational SQLite engine with schema creation, `HasData` seeding, unique index constraints, and `Commit`/`Rollback` transaction behavior.
* **HTTP Pipeline & Security Integration Tests (`WebApplicationFactory<Program>`):** Boots the full ASP.NET Core pipeline in memory to verify HTTP endpoints, security headers (`CSP`, `X-Frame-Options`, `nosniff`), unauthenticated redirect enforcement, and Anti-Forgery token rejection (`400 Bad Request`).

---

## Project Structure

```text
E-Commerce_MVC_ASP_DOTNET_Core/
│
├── .github/
│   └── workflows/
│       └── dotnet-ci.yml                 # GitHub Actions CI build & test pipeline
│
├── ECommerce_WebSite/
│   ├── ECommerce_WebSite/                # ASP.NET Core 8 MVC Web Application
│   │   ├── Areas/                        # Admin Area controllers & views
│   │   ├── Controllers/                  # Customer-facing MVC controllers
│   │   ├── Extensions/                   # Database & role seeding helpers
│   │   ├── Services/                     # Cloudinary storage & validation services
│   │   ├── Views/                        # Razor views & layouts
│   │   ├── wwwroot/                      # Static assets (CSS, JS)
│   │   ├── Program.cs                    # DI container, security middleware & pipeline
│   │   └── appsettings.json
│   │
│   ├── Entities/                         # Data Access Layer
│   │   ├── Data/                         # ECommContext & Fluent API configurations
│   │   ├── Migrations/                   # EF Core migrations
│   │   ├── Models/                       # Domain entities (Product, Category, Order, etc.)
│   │   ├── Repos/                        # Generic Repository (IEntityRepo<T>, EntityRepo<T>)
│   │   ├── UnitOfWork/                   # Unit of Work (IUnitOfWork, UnitOfWork)
│   │   └── Entities.csproj
│   │
│   ├── ECommerce_WebSite.Tests/          # Automated Test Suite
│   │   ├── Controllers/                  # Controller unit tests
│   │   ├── Data/                         # SQLite in-memory Repository & UoW tests
│   │   ├── Helpers/                      # Controller & MockQueryable test helpers
│   │   ├── Integration/                  # WebApplicationFactory HTTP & security tests
│   │   └── Services/                     # Validator unit tests
│   │
│   └── ECommerce_WebSite.sln
│
└── README.md

```

## Technologies Used

### Backend

* C#
* ASP.NET Core MVC
* Entity Framework Core 9

### Database

* Microsoft SQL Server (Production)
* SQLite In-Memory (Integration Testing)

### Cloud Storage
* Cloudinary CDN

### Authentication & Security

* ASP.NET Core Identity
* Cookie Authentication
* CSP
* HSTS
* Anti-Forgery

### Testing & CI/CD
* xUnit
* Moq
* FluentAssertions
* WebApplicationFactory
* GitHub Actions

### Frontend

* Razor Views
* HTML5
* CSS3
* Bootstrap
* jQuery

### State Management

* Session
* TempData
* ViewData

---

## Running the Project Locally

### 1. Clone the repository

```bash
git clone https://github.com/AbdoHalem/E-Commerce_MVC_ASP_DOTNET_Core.git
cd E-Commerce_MVC_ASP_DOTNET_Core
```

### 2. Configure local secrets and Stripe Test Mode

Use .NET 8, EF Core tools 8.0.24, SQL Server and the [Stripe CLI](https://docs.stripe.com/stripe-cli). Run commands from the repository root. Trust the local ASP.NET development certificate and start forwarding signed [snapshot events](https://docs.stripe.com/webhooks) in a separate terminal.

```powershell
dotnet dev-certs https --trust
stripe login
stripe listen --events checkout.session.completed,payment_intent.succeeded,payment_intent.payment_failed,checkout.session.expired,charge.refunded --forward-to https://localhost:7026/webhooks/stripe
```

Keep the listener running. Use the signing secret printed by this listener and the test keys from the same Stripe sandbox. Match the webhook API version to the installed [Stripe.net SDK](https://github.com/stripe/stripe-dotnet). The adapter rejects live secret keys and live events. Hosted Checkout uses the server-side key. The publishable key is reserved for client integrations.

```powershell
$web = "ECommerce_WebSite/ECommerce_WebSite"
dotnet user-secrets set "ConnectionStrings:con1" "Server=.;Database=HalemStoreDb;Trusted_Connection=True;TrustServerCertificate=True;" --project $web
dotnet user-secrets set "Stripe:SecretKey" "<test secret key>" --project $web
dotnet user-secrets set "Stripe:PublishableKey" "<test publishable key>" --project $web
dotnet user-secrets set "Stripe:WebhookSecret" "<listener signing secret>" --project $web
```

Environment variables use `Stripe__SecretKey`, `Stripe__PublishableKey`, `Stripe__WebhookSecret` and `Stripe__StoreUrl`. Set the last value to the trusted public HTTPS origin when hosting elsewhere. Keep credentials out of source control. Configure Cloudinary uploads through `CloudinarySettings:CloudName`, `CloudinarySettings:ApiKey` and `CloudinarySettings:ApiSecret` in User Secrets.

Local admin access is optional. Use a dedicated development database and set `DevelopmentAdmin:UserId` to an existing local Identity user ID in User Secrets, then restart in Development. Removing the setting does not revoke existing roles. Revoke any previously shared demo access separately.

### 3. Apply database migrations

The `20261219221320_TransactionalCheckout` migration adds one payment attempt per order and a webhook receipt table. The next migration, `20261220145630_AddPaymentReviewReason`, records why a payment needs review and whether the order was manually cancelled. Admin order details show the reason and the Stripe payment intent and session IDs. Older reviews have no recorded reason. Approving, rejecting or completing a refund clears the reason.

```powershell
dotnet ef database update --project ECommerce_WebSite/Entities --startup-project ECommerce_WebSite/ECommerce_WebSite
```

### 4. Run the test suite

```powershell
dotnet test ECommerce_WebSite/ECommerce_WebSite.Tests/ECommerce_WebSite.Tests.csproj
```

### 5. Run the application

```powershell
dotnet run --project ECommerce_WebSite/ECommerce_WebSite --launch-profile https
```

Open https://localhost:7026, sign in, save an address and check out with a Stripe test card. Verify the order moves from `AwaitingPayment` to `Processing` after the signed event. Review [Checkout session creation](https://docs.stripe.com/api/checkout/sessions/create?lang=dotnet) and [idempotent requests](https://docs.stripe.com/api/idempotent_requests) for the provider contract.

## Author

**Abdelrahman Abdelhalem**
LinkedIn: [www.linkedin.com/in/abdelrahman-abdelhalem-28040a230](http://www.linkedin.com/in/abdelrahman-abdelhalem-28040a230)
