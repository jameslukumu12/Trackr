# Email intelligence update

This update improves how Trackr identifies employers from recruitment messages.

- Recognises known employer domains and subdomains, including `mail.amazon.jobs` and `amazon.jobs` as Amazon.
- Ignores generic sender labels such as Mail, Careers, Jobs, HR and No Reply, then checks the sender's full email domain.
- Includes canonical names for common employers (for example MongoDB, EY, Deloitte, Microsoft, Intel, Qualcomm and Stripe).
- Uses the email body to extract a role title rather than treating the subject line as the role.
- Uses a safer application matching order: an existing email/application link, exact canonical company match, then an exact legacy subject match. This avoids attaching unrelated emails to a generic "Mail" application.
- If the message does not contain a reliable role title, Trackr leaves it for review instead of inventing one.

Gmail access remains read-only. The update does not send, delete or modify Gmail messages.
