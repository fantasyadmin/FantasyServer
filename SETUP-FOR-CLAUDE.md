# Fantasy League צ'כונה: local setup (instructions for Claude Code)

You are setting up this project on a new Windows machine for a developer who was on the original team.
Follow the steps in order, and check each one before you move on. Ask the developer before anything that installs
software system-wide, and never print or commit secrets.

## What the project is

| Part | Repo | Stack |
|---|---|---|
| App (client) | `github.com/fantasyadmin/FantasyLeague`, branch `rebuild-2026` | Expo SDK 58 · React Native 0.88 · React 19 · React Navigation 7 · TanStack Query 5. Hebrew, RTL |
| Server | `github.com/fantasyadmin/FantasyServer`, branch `rebuild-2026` | ASP.NET Web API 2 on .NET Framework 4.7.2 · Entity Framework 6 (database-first, `ClassLibrary2/Model1.edmx`) · IIS Express |
| Database | SQL Server Express, database `bgroup89_local` | Created from a `.bacpac` file (below) |
| External services | Gmail SMTP (confirmation codes, password reset), Cloudinary (profile pictures) | Credentials live only in `WebAPI/Secrets.config` (git-ignored) |

The game rules and data model are described in `docs/SPEC.md` and `docs/GAME_ECONOMY.md` (in both repos).

Put both repos side by side in one folder:

```
fantasy/
  FantasyLeague/
  FantasyServer/
```

## 1. Prerequisites (ask before installing)

- **Git** and **Node.js 20 LTS or newer**.
- **Visual Studio 2022 Community**, with the "ASP.NET and web development" workload. It brings MSBuild, IIS Express, and the .NET Framework 4.7.2 targeting pack.
- **SQL Server 2019+ Express**, with instance name `SQLEXPRESS`, plus the **sqlcmd** tools.
- **SqlPackage**, to import the database: `dotnet tool install -g microsoft.sqlpackage`. This needs the .NET SDK. Alternatively, use SSMS → Databases → "Import Data-tier Application".

## 2. Clone

```powershell
git clone -b rebuild-2026 https://github.com/fantasyadmin/FantasyServer.git
git clone -b rebuild-2026 https://github.com/fantasyadmin/FantasyLeague.git
```

## 3. Database

There are two options. Use the real one if the developer has it.

1. **Real data.** Guy (the repo owner) sends `bgroup89_full_*.bacpac` privately: WhatsApp, Drive, or email. It holds the real users, so it is never committed.
2. **Shareable copy (in the repo):** `FantasyServer/Database/setup/bgroup89_demo.bacpac`. It has the same leagues, matches, teams and stats, with real people anonymized:
   - E-mails are `player<id>@example.invalid`.
   - Nicknames are `שחקן <id>`.
   - WhatsApp links and confirmation codes are removed.
   - **Every account's password is `Demo1234!`.**

Import the file (the paths are relative to the `fantasy` folder):

```powershell
sqlpackage /a:Import /tsn:"localhost\SQLEXPRESS" /tdn:bgroup89_local /ttsc:True /sf:"FantasyServer\Database\setup\bgroup89_demo.bacpac"
```

The bacpac already contains every schema change. The scripts in `FantasyServer/Database/*.sql` are the history, and are idempotent: `schema-v3.sql` can be re-run safely. The attendance tables (`Match_attendance`, `Match_split`, `Match_team`) are also created automatically by the server on first use.

### Demo accounts (password `Demo1234!`)

| E-mail | Role |
|---|---|
| `demo.alon@test.local` | Manager of league **1007** "הליגה של השכונה" (12 players, upcoming match, attendance, team split) |
| `demo.p1@test.local` … `demo.p8@test.local` | Players in league 1007 |
| `demo.boaz@test.local`, `demo.gil@test.local`, `demo.daniel@test.local`, `noam.new@test.local` | Other demo players |

League **22** ("Waadia") is the biggest real league: 22 players. Its manager is user 100. In the shareable copy, sign in as `player100@example.invalid` with `Demo1234!`.

## 4. Server configuration (secrets)

In `FantasyServer/WebAPI/`:

1. Copy `ConnectionStrings.config.example` → `ConnectionStrings.config`. The example already points at `localhost\SQLEXPRESS` / `bgroup89_local` with Windows authentication.
2. Copy `Secrets.config.example` → `Secrets.config` and fill it in:
   - `Jwt.Secret`: any random string of 64 characters. Generate it; don't reuse one from elsewhere.
   - `Mail.Mode`: use **`file`** for development. Mails are then written to `WebAPI/App_Data/outbox/*.html` instead of being sent; open the newest file to read the 6-digit sign-up code. Use `smtp` only for real sending.
   - `Smtp.User` / `Smtp.Password`: the project's Gmail account and its **app password**. Get them from Guy privately; they're only needed when `Mail.Mode=smtp`.
   - `Cloudinary.CloudName` / `ApiKey` / `ApiSecret`: get them from Guy privately. The cloud name is `daslultxe`, and pictures go to the folder `fantasy-league/players`. Without these, everything works except uploading a profile picture.

Both files are git-ignored. Never commit them, and never paste their values into chat or logs.

## 5. Build and run the server

```powershell
& "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe" FantasyServer\ClassLibrary1.sln -restore -p:RestorePackagesConfig=true -v:q -nologo
Start-Process "C:\Program Files\IIS Express\iisexpress.exe" -ArgumentList '/path:"<FULL PATH>\FantasyServer\WebAPI"','/port:50123'
```

The API is now at `http://localhost:50123/api`. On Windows, start IIS Express from PowerShell or cmd, not Git Bash, because path conversion breaks the `/path:` argument.

Check that it works: `POST http://localhost:50123/api/LogIn/5` with `{"email":"demo.alon@test.local","password":"Demo1234!"}` should return 200 and a `token`.

## 6. Run the app

```powershell
cd FantasyLeague
copy .env.example .env      # then set: EXPO_PUBLIC_API_BASE=http://localhost:50123/api
npm install
npx expo start --web        # browser at http://localhost:8081 (use a phone-sized window)
```

- **On a phone with Expo Go:** run `npx expo start`. Set `EXPO_PUBLIC_API_BASE` to the PC's LAN IP (for example `http://192.168.1.20:50123/api`). IIS Express must then accept that host, which needs a binding for the IP plus a URL ACL. The simpler route is a tunnel such as `ngrok http 50123`.
- **If changes don't show up** (Metro serves a stale bundle, which is common on OneDrive paths), stop Metro and run `npx expo start --web --clear`.

## 7. Tests

With the server running and the database imported:

```powershell
powershell -ExecutionPolicy Bypass -File FantasyServer\Tests\e2e-api.ps1          # 80+ API checks (auth, mail flow, market, results, managers)
powershell -ExecutionPolicy Bypass -File FantasyServer\Tests\e2e-attendance.ps1   # attendance + team split
```

- **Requirements:** both scripts need `Mail.Mode=file` and the demo accounts in league 1007.
- **Database:** they write to `bgroup89_local` and remove their own test data at the end (`Tests/cleanup-test-data.sql`).

## 8. Things to know

- **Login:** a JWT is required on every endpoint except LogIn / Register / SendEmail / ForgotPassword. `Auth.Enforce=false` in `Web.config` turns this off; it exists only for rolling out the server before the app.
- **Passwords:** stored as PBKDF2 (`v2$...`). Old SHA-256 hashes still work and are upgraded on the next login. "Forgot password" e-mails a temporary password, and "Change password" is in the profile screen.
- **Sign-up codes:** 6 digits, valid for 1 hour. 5 wrong tries lock the address for 15 minutes, and 5 failed logins lock the account for 15 minutes.
- **Manager rights:** they belong to the league membership (`Listed_in.is_manager`). A player can manage one league and play in another.
- **Live updates:** attendance updates every 8 seconds while the app is open. There are no push notifications yet; they would need an Expo/EAS project ID.
- **Profile pictures:** Cloudinary, with uploads signed by the server (`api/UploadSignature`). Old Firebase pictures are gone, because Google closed the free bucket, so those players show their initial.
- **Hosting:** the original server (`proj.ruppin.ac.il/bgroup89`) is no longer relevant. Use the local setup, or any Windows/IIS host with SQL Server.
