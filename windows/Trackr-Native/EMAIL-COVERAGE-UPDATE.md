# Gmail sync coverage update

- Gmail sync now searches recruitment-related messages from the last 365 days instead of only the newest 25 messages from the last 30 days.
- It follows Gmail page tokens and checks up to 300 matching messages per sync.
- The local email-event retention limit is 300 so older application confirmations remain available for matching and review.
- Added explicit employer-domain recognition for Stripe, Qualcomm, Globalization Partners (G-P), and General Motors (GM), including common domain variants.
- Added canonical aliases for Globalization Partners/G-P and General Motors/GM.
- If a recognised employer and a credible role title are found in an application-related email but the stage wording is unusual, Trackr can still create an Applied application and flag the email for review rather than silently ignoring it.
- Gmail remains read-only. Trackr does not send, delete, or modify Gmail messages.

After installing this update, run Gmail Sync again. It will fetch older matching messages that were outside the previous 30-day/25-message window, subject to the 300-message sync cap.
