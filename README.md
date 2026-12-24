# Trackr

**A career application tracker built to keep the job search organised.**

Trackr brings job and internship applications, recruitment emails, interviews, contacts and supporting documents into one place. The project has an original local web prototype and a newer native Windows desktop version.

## What Trackr is designed to do

- Track applications through Saved, Applying, Applied, Assessment, Interview, Final Stage, Offer and Rejected.
- Keep role details, application dates, deadlines, notes and employer information together.
- Connect to Gmail using OAuth and read-only access to identify recruitment updates.
- Review uncertain email classifications before changing an application's status.
- Track interviews, contacts and documents alongside applications.
- Show pipeline statistics and application progress.

## Current repository contents

The files at the repository root are the original Node.js / HTML / CSS / JavaScript prototype. The newer Windows desktop application is built with C#, .NET 8 and WPF. Its complete source has not yet been added to this repository revision, so the current root-level code should be treated as the earlier prototype rather than the latest desktop build.

## Run the web prototype

Requirements: Node.js 18 or later.

1. Clone the repository.
2. Copy .env.example to .env if you plan to configure the Gmail web OAuth flow.
3. Run:

    node server.js

Then open http://localhost:3000.

No external npm packages are required for the prototype.

## Gmail integration

The prototype supports a Google OAuth client and the Gmail API. It requires a Google Cloud project with the Gmail API enabled and OAuth client values configured locally.

Keep OAuth client secrets and tokens private. Trackr's Gmail integration is intended to use read-only access; never commit personal inbox data, refresh tokens or OAuth client JSON to source control.

## Technology

- Original prototype: JavaScript, Node.js, HTML and CSS.
- Native desktop version: C#, .NET 8 and WPF.
- Email integration: Gmail API and OAuth 2.0.
- Prototype storage: local JSON data.

## Security

Local data and secrets should stay on the developer's machine. The repository excludes local runtime data, environment files, OAuth credentials, tokens, build output and published executables using .gitignore.

The native Windows source will be added here as a separate project directory so the original prototype can remain available for reference.