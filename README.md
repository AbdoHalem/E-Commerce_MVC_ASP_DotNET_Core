# Halem Store – ASP.NET Core MVC E-Commerce Platform 🛒

[![.NET Build & Test CI](https://github.com/AbdoHalem/E-Commerce_MVC_ASP_DOTNET_Core/actions/workflows/dotnet-ci.yml/badge.svg)](https://github.com/AbdoHalem/E-Commerce_MVC_ASP_DOTNET_Core/actions/workflows/dotnet-ci.yml)

**Live Demo:** [https://halemstore.runasp.net/](https://halemstore.runasp.net/)
**Repository:** [https://github.com/AbdoHalem/E-Commerce_MVC_ASP_DOTNET_Core](https://github.com/AbdoHalem/E-Commerce_MVC_ASP_DOTNET_Core)

## Demo Credentials (Recruiter Access)

To explore the **Admin Dashboard** (Product, Category, and Order Management) on the live demo, use the following pre-configured demo account:
* **Email:** `abdohalem305@gmail.com` *
* **Password:** `1234@Abdo` *
---

## Overview

**Halem Store** is a production-hardened full-stack E-Commerce web application built with **ASP.NET Core 8 MVC** and **Entity Framework Core**. Originally initiated during the Information Technology Institute (ITI) track, the platform was upgraded with enterprise security headers, optimistic concurrency control, cloud media storage via **Cloudinary CDN**, an automated **76-test suite**, and a **GitHub Actions CI/CD pipeline**.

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

The solution includes a **76-test automated suite** (`ECommerce_WebSite.Tests`) executed automatically on every push and pull request to `main` via **GitHub Actions** (`.github/workflows/dotnet-ci.yml`):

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
│   ├── ECommerce_WebSite.Tests/          # Automated Test Suite (76 Tests)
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

### 2. Configure application settings

Update `ECommerce_WebSite/ECommerce_WebSite/appsettings.json` uwith your SQL Server connection string and Cloudinary credentials:

```json
"ConnectionStrings": {
  "con1": "Server=.;Database=HalemStoreDb;Trusted_Connection=True;TrustServerCertificate=True;"
},
"CloudinarySettings": {
  "CloudName": "your-cloud-name",
  "ApiKey": "your-api-key",
  "ApiSecret": "your-api-secret"
}
```

### 3. Apply database migrations

```powershell
dotnet ef database update --project ECommerce_WebSite/Entities --startup-project ECommerce_WebSite/ECommerce_WebSite
```

### 4. Run the test suite

```powershell
dotnet test ECommerce_WebSite/ECommerce_WebSite.Tests/ECommerce_WebSite.Tests.csproj
```

### 5. Run the application

Run the `ECommerce_WebSite` project using:

```
F5 (Visual Studio)
```

or

```
dotnet run --project ECommerce_WebSite/ECommerce_WebSite
```

---

## Author

**Abdelrahman Abdelhalem**
LinkedIn: [www.linkedin.com/in/abdelrahman-abdelhalem-28040a230](http://www.linkedin.com/in/abdelrahman-abdelhalem-28040a230)
