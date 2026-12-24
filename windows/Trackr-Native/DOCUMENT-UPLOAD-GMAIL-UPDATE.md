# Document upload and Gmail sync update

## Documents
- Upload common document formats from the Documents page.
- Files are copied into `%LOCALAPPDATA%\\Trackr\\Documents` so they remain available if the original download is moved.
- Open a selected uploaded file using its default Windows application.
- Edit document metadata without changing the uploaded file.
- Delete a document record and its stored copy after confirmation.
- Existing document records remain compatible; records without a file show `Not uploaded`.

## Gmail
- Keeps the existing Gmail OAuth desktop flow and `gmail.readonly` scope.
- Sync search window increased to 730 days and includes common application language plus Stripe, Qualcomm, Globalization Partners and General Motors.
- Continues to fetch full message payloads and store the decoded email body for application matching and review.
- OAuth tokens and the copied OAuth client JSON remain in `%LOCALAPPDATA%\\Trackr`; this update does not delete or reset them.

The Gmail search is still capped by the configured sync limit (300 messages per sync). If a message is older than two years or outside the search terms, it may not be returned by this search.
