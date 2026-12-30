# Drinkapp API (ASP.NET Core, .NET 10, Firebase)

The database is **Cloud Firestore** (Firebase console > Firestore Database). The website is served by **Firebase Hosting**, and this API runs on **Cloud Run**; Hosting forwards every `/api/...` request to it, so the site and API share one address (no CORS, cookies just work).

> **Status: written but not yet compiled or run.** There was no .NET SDK where this was written, so it has only been
> syntax-checked. Expect a few small compile errors on the first build (see "If the first build fails").
> The front end in `../frontend` was tested in a browser against a stand-in API.

## What you need

- Visual Studio 2022 17.14+ or Visual Studio 2026 with the **ASP.NET and web development** workload
- .NET 10 SDK (`dotnet --version` prints 10.x)
- A Google account for Firebase
- Node.js (for the Firebase CLI) and the Google Cloud CLI (`gcloud`)
- Java (only for the local Firestore emulator; the CLI tells you the version it wants)

## 1. Create the Firebase project and database (in the console)

1. Go to https://console.firebase.google.com, click **Add project**, name it (for example `drinkapp-nairobi`). Note the **project ID** it shows.
2. **Build > Firestore Database > Create database > Production mode.**
3. **Choose the location carefully. It cannot be changed later.** Pick the same region you will use for Cloud Run:
   - `africa-south1` (Johannesburg) is a Firestore option and is the closest to Nairobi, but Firebase Hosting cannot forward to Cloud Run in Africa, so the API would sit in another continent and every order would make several slow trips to Johannesburg.
   - `europe-west1` (Belgium) works for both, so the API and database sit side by side. This is the default in `firebase.json`.
4. Upgrade the project to the **Blaze (pay as you go)** plan: Cloud Run needs it. Then set a **budget alert** (Billing > Budgets) so a surprise cannot grow quietly. I have not priced this; check Google's current free tier and rates.
5. **Project settings > Users and permissions:** only add people you trust as members. Anyone with project access can read the `users` collection, which holds password hashes.

## 2. Install the tools and sign in

```
npm install -g firebase-tools
firebase login
gcloud auth login
gcloud auth application-default login
```

Put your project ID in `.firebaserc` (repo root), replacing `REPLACE-WITH-YOUR-FIREBASE-PROJECT-ID`.

## 3. Secrets (never put these in appsettings.json)

In Visual Studio: right-click the project > **Manage User Secrets**:

```json
{
  "Firebase": { "ProjectId": "your-project-id" },
  "Seed": { "AdminName": "Your Name", "AdminPhone": "0712345678", "AdminPassword": "choose-a-strong-password-1" }
}
```

CLI alternative, from `backend/DrinkApp.Api`:

```
dotnet user-secrets set "Firebase:ProjectId" "your-project-id"
dotnet user-secrets set "Seed:AdminPhone" "0712345678"
dotnet user-secrets set "Seed:AdminPassword" "..."
```

The first admin and the six categories are created on startup if they do not exist. Do not download a service-account key file: use `gcloud auth application-default login` locally and the Cloud Run identity in production.

## 4. Run on your computer

**With the local emulator (safe, free, no real data):** in a terminal at the repo root run

```
firebase emulators:start --only firestore
```

then in Visual Studio choose the **https (emulator)** launch profile and press F5. The emulator's web page (http://localhost:4000) lets you browse the data, like the console does.
For the emulator you can use any project ID, such as `demo-drinkapp`.

**Against your real Firestore:** choose the **https (real Firestore)** profile instead. Use https either way: the sign-in cookie is Secure.

The shop opens at https://localhost:7180/ and the admin area at https://localhost:7180/admin/index.html.

## 5. Put it online

Run these from the repo root. Replace `PROJECT_ID`.

```
# 1. Deploy the API to Cloud Run (builds the Dockerfile in the cloud)
gcloud run deploy drinkapp-api --source backend/DrinkApp.Api --region europe-west1 --project PROJECT_ID --allow-unauthenticated --set-env-vars Firebase__ProjectId=PROJECT_ID

# 2. Deploy the website and the Firestore rules
firebase deploy --only hosting,firestore:rules
```

`--allow-unauthenticated` is needed because Firebase Hosting calls the API as the public. The API checks every sign-in itself.
Run the app once locally against your real Firestore (step 4) before going live so the admin account exists; then you never put the admin password into the cloud.
Give the Cloud Run service account the **Cloud Datastore User** role (IAM) so it can read and write Firestore.

## Roles

| Role | Can do |
|---|---|
| Admin | Everything: dashboard and analytics, users and roles, products (including delete), categories, orders |
| Staff | Orders (quote, pack, dispatch, deliver, mark paid) and products (add, edit, stock). No delete, analytics or users |
| Customer | Browse, order, see their own orders |

Anyone can order without an account. Changing someone's role, switching them off, or resetting their password signs them out.

## Shop settings

In `appsettings.json` under `Shop`: `Hours`, `MinOrder`, `FreeOver` and `FreeAreas` (an order's area text that contains any of these words gets free delivery; add nearby estates here). A number switches `MinOrder` or `FreeOver` on; `null` switches it off. `Hours` can be `null` or `{ "Always": true }`. On Cloud Run set them as environment variables, for example `Shop__FreeAreas__1=Jericho`.

## Order flow

Inside a free area the order starts as `confirmed`. Elsewhere it starts as `awaitingQuote`: staff read the Uber price and enter it on the Orders page (status becomes `quoted`), the customer confirms on the tracking page (or staff confirm by phone), then it moves to packed, dispatched and delivered. Stock is taken when the order is placed and returned if it is cancelled. Cash orders are marked paid on delivery.

## How the data is stored

Collections: `users`, `phones` (keeps phone numbers unique), `categories`, `products`, `orders` (items are inside the order), `visitDays` (one document per day), `productImages` (one document per product photo, stored as text), `counters` (keeps ids as 1, 2, 3...). Queries are written so **no Firestore composite indexes are needed**. Prices are stored as numbers rounded to 2 places.

## If the first build fails

- **A type from `Microsoft.AspNetCore.Identity` (PasswordHasher) is not found:** add the package `Microsoft.Extensions.Identity.Core` (10.0.*).
- **Package version not found:** change `3.*` or `10.0.*` to the newest version shown on nuget.org.
- **Firestore error at runtime** about credentials: run `gcloud auth application-default login`, or use the emulator profile.
- **Anything else:** copy the exact error text and send it back; most will be one-line fixes.

## Known gaps before going live

- Phone numbers are not verified (no SMS). That is why order tracking needs the order number plus the phone number, and customer orders are linked by account only.
- No online payment yet. M-Pesa (Daraja STK push), card and cash are recorded as choices, and staff mark orders paid by hand. Daraja needs a public HTTPS callback URL, which Cloud Run provides.
- No image upload: products use a picture shape or an https image address.
- The dashboard reads every order in the chosen date range (one Firestore read each), which is fine for a small shop. The day's visit document takes about one write per second, so a very busy day could drop a few counts.
- Admin pages are only as safe as the admin passwords: use long ones, and turn on 2-step verification on every Google account that can open the Firebase console.

## Product photos and live order alerts

- **Photos.** Staff take or choose a picture on the Products page. The browser shrinks it to about 800 pixels (usually 40 to 200 KB) and the API stores it in the `productImages` collection, so no Cloud Storage bucket or extra billing is needed. Each photo is read from Firestore once per browser, because the shop caches it for a year. If the catalogue grows into thousands of photos, move them to Cloud Storage and keep `imageUrl` pointing at the new address.
- **Live alerts.** Every admin page asks `GET /api/admin/orders/feed` every 10 seconds. A new order shows a banner, puts the count in the tab title, and (after staff tap **Alerts: off** to switch it on) plays a chime and shows a browser notification. Browsers slow down background tabs, so an alert in a hidden tab can arrive up to about a minute late. Alerts when the page is closed need push notifications, which are a later step.
