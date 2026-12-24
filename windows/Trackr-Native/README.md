# Trackr Native for Windows

Native C# / .NET 8 WPF desktop application for tracking job and internship applications.

## Included features
- Application dashboard, pipeline and application details.
- Gmail desktop OAuth sign-in and read-only inbox synchronisation.
- Recruitment email classification and review queue.
- Bulk approve/ignore from the review queue and recent email activity.
- Interview tracking and desktop reminders.
- Contacts, document management and analytics.
- Trackr T application icon and refreshed sidebar navigation.

## Build
Requirements: Windows 10/11 x64 and the .NET 8 SDK. Run `build-windows.bat`; it restores dependencies and publishes the app to `publish-update/Trackr.exe`. Keep the entire `publish-update` folder together. The framework-dependent output requires the .NET 8 Desktop Runtime on machines that do not have the .NET 8 SDK.

## Gmail setup
In Google Cloud, enable the Gmail API, configure the OAuth consent screen and create an OAuth client with application type **Desktop app**. Add your Google account as a test user while the consent screen is in Testing. In Trackr, open Email Sync, choose Connect Gmail and select the downloaded client JSON. The app requests read-only Gmail access and Google profile access. It cannot send, delete or modify messages.

## Local data and credentials
The checked-in `data.json` is a clean empty starter template. Live application records and OAuth credentials are stored locally under `%LOCALAPPDATA%\\Trackr`. Never commit your own `data.json`, `google-oauth-client.json` or `GoogleOAuthTokens` folder.
