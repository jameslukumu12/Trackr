Trackr CRUD update

Added full create, edit and delete workflows for:
- Interviews: add from the page header; select a row to edit or delete.
- Contacts: add from the page header; select a row to edit or delete.
- Documents: add from the page header; select a row to edit or delete.

All changes are saved through the existing TrackrStore to the existing local data file. The update does not intentionally reset or replace user data or Gmail credentials. Deletions require confirmation.

Build on Windows with the included build-windows.bat. A Windows WPF build could not be run in this environment, so test the build before replacing the currently working installation.
