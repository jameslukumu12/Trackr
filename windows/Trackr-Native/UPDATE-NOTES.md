# Trackr update notes

## Email recognition
- Known employer domains are matched before sender display names (including `mail.amazon.jobs` -> Amazon).
- Recruitment platform domains such as Workday, Greenhouse and Lever are not treated as employers.
- For recruitment-platform senders, Trackr tries to identify the employer from the email body first.
- Sender labels such as Mail, No Reply, Xbox and ChatGPT are not blindly accepted as company names.
- Job title extraction uses the message body, not the subject line. If the employer or role cannot be identified confidently, the message should remain for review rather than creating a guessed application.

## Layout
- More balanced page margins and sidebar padding.
- Sidebar active selection remains purple while hovering another navigation item; hover now uses a subtle outline instead of changing the selected fill.
- Reduced navigation text size slightly and improved vertical spacing.

## Build
Run `build-windows.bat` on Windows with the .NET 8 SDK installed. Keep the existing working Trackr installation and data as a backup until the updated build has been tested.
