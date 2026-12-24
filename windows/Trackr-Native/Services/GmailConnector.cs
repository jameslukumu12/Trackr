using System.IO;
using System.Net.Http;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Gmail.v1;
using Google.Apis.Gmail.v1.Data;
using Google.Apis.Services;
using Google.Apis.Util.Store;
using Trackr.Native.Models;

namespace Trackr.Native.Services;

public sealed class GmailConnector
{
    private static readonly string[] Scopes = [GmailService.Scope.GmailReadonly, "https://www.googleapis.com/auth/userinfo.profile"];
    private readonly TrackrStore _store;
    private GmailService? _service;
    public GmailConnector(TrackrStore store) => _store = store;
    public bool IsConnected => _service is not null && _store.Data.Gmail.Connected;

    public async Task RestoreAsync()
    {
        var savedCredentials = Path.Combine(_store.DataDirectory, "google-oauth-client.json");
        if (_store.Data.Gmail.Connected && File.Exists(savedCredentials))
            await ConnectAsync(savedCredentials);
    }

    public async Task<string> ConnectAsync(string credentialsPath)
    {
        if (!File.Exists(credentialsPath)) throw new FileNotFoundException("Google OAuth credentials file was not found.", credentialsPath);
        var savedCredentials = Path.Combine(_store.DataDirectory, "google-oauth-client.json");
        if (!Path.GetFullPath(credentialsPath).Equals(Path.GetFullPath(savedCredentials), StringComparison.OrdinalIgnoreCase))
            File.Copy(credentialsPath, savedCredentials, true);
        using var stream = new FileStream(savedCredentials, FileMode.Open, FileAccess.Read);
        var secrets = GoogleClientSecrets.FromStream(stream);
        var tokenFolder = Path.Combine(_store.DataDirectory, "GoogleOAuthTokens");
        var credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
            secrets.Secrets, Scopes, "trackr-user", CancellationToken.None,
            new FileDataStore(tokenFolder, true));
        _service = new GmailService(new BaseClientService.Initializer
        {
            HttpClientInitializer = credential,
            ApplicationName = "Trackr Desktop"
        });
        await RefreshAccountProfileAsync(credential);
        _store.Data.Gmail.Connected = true;
        _store.Save();
        return _store.Data.Gmail.Email;
    }

    private async Task RefreshAccountProfileAsync(UserCredential credential)
    {
        // Gmail's users.getProfile endpoint only returns the email address. Google
        // userinfo.profile supplies the signed-in account's actual display name.
        var gmailProfile = await _service!.Users.GetProfile("me").ExecuteAsync();
        var email = gmailProfile.EmailAddress ?? "Connected Gmail account";
        var name = "";
        try
        {
            var accessToken = await credential.GetAccessTokenForRequestAsync();
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/oauth2/v2/userinfo");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await new HttpClient().SendAsync(request);
            response.EnsureSuccessStatusCode();
            using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (json.RootElement.TryGetProperty("name", out var nameElement)) name = nameElement.GetString() ?? "";
            if (json.RootElement.TryGetProperty("email", out var emailElement) && !string.IsNullOrWhiteSpace(emailElement.GetString()))
                email = emailElement.GetString()!;
        }
        catch
        {
            // Keep the Gmail address as a safe fallback if profile access is unavailable.
        }
        _store.Data.Gmail.Email = email;
        _store.Data.Profile.Email = email;
        _store.Data.Profile.Name = string.IsNullOrWhiteSpace(name) ? email.Split('@')[0] : name;
        _store.Save();
    }

    public async Task<int> SyncAsync(int limit = 300)
    {
        if (_service is null) throw new InvalidOperationException("Connect Gmail first.");
        var known = _store.Data.EmailEvents.Select(x => x.GmailMessageId)
            .Where(x => !string.IsNullOrWhiteSpace(x)).ToHashSet(StringComparer.Ordinal);

        // The previous sync only checked the newest 25 messages from the last 30 days.
        // That silently missed older internship confirmations and busy inboxes. Search
        // a full year of recruitment-related mail and follow Gmail page tokens.
        var messageIds = new List<string>();
        string? pageToken = null;
        do
        {
            var request = _service.Users.Messages.List("me");
            request.MaxResults = Math.Min(100, Math.Max(1, limit - messageIds.Count));
            // Include common recruitment language and the employers the user has asked Trackr
            // to recognise. Gmail's query is still bounded by a two-year window and the
            // requested result limit; it does not scan or download the entire mailbox.
            request.Q = "newer_than:730d {application applied internship intern assessment interview offer recruiter recruitment " +
                        "\"thank you for applying\" \"application received\" \"your application\" " +
                        "Stripe Qualcomm \"Globalization Partners\" \"General Motors\"}";
            request.PageToken = pageToken;
            var page = await request.ExecuteAsync();
            messageIds.AddRange((page.Messages ?? []).Select(m => m.Id).Where(id => !string.IsNullOrWhiteSpace(id)));
            pageToken = page.NextPageToken;
        }
        while (!string.IsNullOrWhiteSpace(pageToken) && messageIds.Count < limit);

        var messages = messageIds.Where(id => !known.Contains(id)).Reverse().ToList();
        var count = 0;
        foreach (var messageId in messages)
        {
            var item = new Message { Id = messageId };
            var message = await _service.Users.Messages.Get("me", item.Id).ExecuteAsync();
            var headers = message.Payload?.Headers ?? [];
            string Header(string name) => headers.FirstOrDefault(h => h.Name?.Equals(name, StringComparison.OrdinalIgnoreCase) == true)?.Value ?? "";
            var body = ReadText(message.Payload);
            var email = new EmailEvent
            {
                GmailMessageId = item.Id,
                Subject = Header("Subject"), From = Header("From"), To = Header("To"), Cc = Header("Cc"), Body = body, Snippet = message.Snippet ?? "",
                ReceivedAt = DateTimeOffset.FromUnixTimeMilliseconds(message.InternalDate ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()).LocalDateTime.ToString("g")
            };
            ProcessEmail(email, body);
            _store.Data.EmailEvents.Insert(0, email);
            count++;
        }
        _store.Data.EmailEvents = _store.Data.EmailEvents.Take(300).ToList();
        // Re-process saved message bodies too, so older imported rows can gain a real job title.
        foreach (var savedEmail in _store.Data.EmailEvents.OrderBy(e => DateTime.TryParse(e.ReceivedAt, out var received) ? received : DateTime.MinValue))
            ProcessEmail(savedEmail, savedEmail.Body ?? savedEmail.Snippet);
        _store.Data.Gmail.LastSync = DateTime.Now.ToString("g");
        _store.Save();
        return count;
    }


    public async Task<EmailEvent> LoadFullEmailAsync(EmailEvent email)
    {
        if (_service is null) throw new InvalidOperationException("Connect Gmail first to load the full email.");
        if (string.IsNullOrWhiteSpace(email.GmailMessageId)) throw new InvalidOperationException("This email has no Gmail message ID.");
        var message = await _service.Users.Messages.Get("me", email.GmailMessageId).ExecuteAsync();
        var headers = message.Payload?.Headers ?? [];
        string Header(string name) => headers.FirstOrDefault(h => h.Name?.Equals(name, StringComparison.OrdinalIgnoreCase) == true)?.Value ?? "";
        email.Subject = Header("Subject");
        email.From = Header("From");
        email.To = Header("To");
        email.Cc = Header("Cc");
        email.Snippet = message.Snippet ?? email.Snippet;
        email.Body = ReadText(message.Payload);
        email.ReceivedAt = DateTimeOffset.FromUnixTimeMilliseconds(message.InternalDate ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()).LocalDateTime.ToString("g");
        _store.Save();
        return email;
    }

    public Task DisconnectAsync()
    {
        _service = null;
        _store.Data.Gmail = new GmailState();
        _store.Save();
        var tokenFolder = Path.Combine(_store.DataDirectory, "GoogleOAuthTokens");
        if (Directory.Exists(tokenFolder)) Directory.Delete(tokenFolder, true);
        var clientFile = Path.Combine(_store.DataDirectory, "google-oauth-client.json");
        if (File.Exists(clientFile)) File.Delete(clientFile);
        return Task.CompletedTask;
    }

    private void ProcessEmail(EmailEvent ev, string body)
    {
        var text = $"{ev.Subject} {ev.Snippet} {body}";
        var lower = text.ToLowerInvariant();
        (string Stage, double Confidence, string Reason)? match = null;
        var rules = new (string Pattern, string Stage, double Confidence, string Reason)[]
        {
            ("(delighted|pleased|happy) to (offer|confirm)|job offer|offer of employment|we would like to offer", "Offer", .96, "Offer wording detected"),
            ("(unfortunately|regret to inform|not progressed|not moving forward|unsuccessful|other candidates)", "Rejected", .94, "Rejection wording detected"),
            ("(final interview|final stage|assessment centre|assessment center)", "Final Stage", .90, "Final-stage wording detected"),
            ("(invite|invitation).*interview|interview.*(invite|scheduled|booking)|meet (with|our) team", "Interview", .92, "Interview invitation detected"),
            ("(online assessment|psychometric|aptitude test|video assessment|game-based assessment|complete.*assessment)", "Assessment", .90, "Assessment request detected"),
            ("(thank you for applying|application received|received your application|application has been submitted|we have received your application|your application (?:was|has been) submitted|successfully submitted your application|application confirmation|application acknowledged|we(?:'|’)ve received your application)", "Applied", .87, "Application confirmation detected")
        };
        foreach (var rule in rules)
            if (System.Text.RegularExpressions.Regex.IsMatch(lower, rule.Pattern)) { match = (rule.Stage, rule.Confidence, rule.Reason); break; }

        ev.Company = ExtractCompany(ev.From, ev.Subject, body);
        var extractedRole = ExtractRole(body);
        // Prefer an existing explicit email-to-application link, then match the
        // canonical employer name. Do not attach an email to an arbitrary generic
        // "Mail" row: that can mix messages from different employers.
        var app = !string.IsNullOrWhiteSpace(ev.ApplicationId)
            ? _store.Data.Applications.FirstOrDefault(a => a.Id == ev.ApplicationId)
            : null;
        app ??= _store.Data.Applications.FirstOrDefault(a => ev.Company.Length > 0 &&
            string.Equals(CanonicalCompany(a.Company), CanonicalCompany(ev.Company), StringComparison.OrdinalIgnoreCase));
        // Repair legacy auto-created rows only when the email subject matches that
        // row's stored role/subject, which ties the correction to this message.
        app ??= _store.Data.Applications.FirstOrDefault(a => a.Source == "Email Sync" &&
            string.Equals(a.Role, ev.Subject, StringComparison.OrdinalIgnoreCase));
        if (app is not null && ev.Company.Length > 0 && app.Source == "Email Sync" &&
            (app.Company.Equals("Mail", StringComparison.OrdinalIgnoreCase) ||
             app.Company.Equals("Myworkday", StringComparison.OrdinalIgnoreCase) ||
             app.Company.Equals("Workday", StringComparison.OrdinalIgnoreCase) ||
             app.Company.Equals("Xbox", StringComparison.OrdinalIgnoreCase) ||
             app.Company.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase)))
            app.Company = ev.Company;

        // Some genuine application confirmations use unusual wording and do not
        // match a stage keyword. If the sender identifies a real employer and the
        // body contains a credible role title, still create an Applied record.
        if (app is null && ev.Company.Length > 0 && (match is not null || extractedRole is not null))
        {
            app = new ApplicationItem
            {
                Company = ev.Company,
                Role = extractedRole ?? "Role to confirm",
                Stage = "Applied",
                DateApplied = match?.Stage == "Applied" ? ApplicationDateFromEmail(ev.ReceivedAt) : "",
                Notes = extractedRole is null ? "Role could not be confidently identified from the email; please review." : "Created automatically from email.",
                Source = "Email Sync"
            };
            _store.Data.Applications.Add(app);
        }
        else if (app is not null && extractedRole is not null &&
                 (app.Source == "Email Sync" || string.Equals(app.Role, ev.Subject, StringComparison.OrdinalIgnoreCase) || app.Role == "Role to confirm"))
        {
            app.Role = extractedRole;
        }

        if (match is null)
        {
            ev.Status = app is not null && extractedRole is not null ? "review" : "ignored";
            ev.Reason = app is not null && extractedRole is not null
                ? "Employer and role detected; application status needs review"
                : "No application-stage wording detected";
            if (app is not null) ev.ApplicationId = app.Id;
            return;
        }

        ev.SuggestedStage = match.Value.Stage;
        ev.Confidence = match.Value.Confidence;
        ev.Reason = match.Value.Reason;
        if (app is null) { ev.Status = "review"; return; }
        ev.ApplicationId = app.Id;

        // The application date is the date of the original application confirmation,
        // not the date of a later assessment, interview, rejection, or sync. Only
        // update records created/managed by Email Sync so manually entered dates stay intact.
        if (match.Value.Stage == "Applied" && app.Source == "Email Sync")
        {
            var confirmationDate = ApplicationDateFromEmail(ev.ReceivedAt);
            if (!string.IsNullOrWhiteSpace(confirmationDate))
                app.DateApplied = string.IsNullOrWhiteSpace(app.DateApplied)
                    ? confirmationDate
                    : EarlierDate(app.DateApplied, confirmationDate);
        }
        if (ev.Confidence >= .88)
        {
            app.Stage = ev.SuggestedStage;
            app.UpdatedAt = DateTime.Now.ToString("s");
            app.Source = "Email Sync";
            ev.Status = "applied";
        }
        else ev.Status = "review";
    }

    private static string ApplicationDateFromEmail(string receivedAt)
    {
        // Gmail InternalDate is converted to the user's local time before it is stored.
        // Parse that timestamp and keep only its calendar date for Date Applied.
        return DateTime.TryParse(receivedAt, System.Globalization.CultureInfo.CurrentCulture,
            System.Globalization.DateTimeStyles.AssumeLocal, out var received)
            ? received.ToString("yyyy-MM-dd")
            : "";
    }

    private static string EarlierDate(string existingDate, string confirmationDate)
    {
        if (!DateTime.TryParse(existingDate, out var existing)) return confirmationDate;
        if (!DateTime.TryParse(confirmationDate, out var confirmation)) return existingDate;
        return (confirmation.Date < existing.Date ? confirmation : existing).ToString("yyyy-MM-dd");
    }

    private static string ExtractCompany(string from, string subject, string body)
    {
        // 1) A known employer domain is the strongest signal. Match the complete
        // suffix so mail.amazon.jobs is correctly recognised as Amazon.
        var address = System.Text.RegularExpressions.Regex.Match(from,
            @"(?i)[A-Z0-9._%+-]+@(?<domain>[A-Z0-9.-]+\.[A-Z]{2,})");
        var domain = address.Success ? address.Groups["domain"].Value.TrimEnd('.').ToLowerInvariant() : "";
        var knownDomainCompany = string.IsNullOrWhiteSpace(domain) ? "" : CompanyFromDomain(domain);
        if (!string.IsNullOrWhiteSpace(knownDomainCompany) && knownDomainCompany != "Workday")
            return knownDomainCompany;

        // 2) Recruitment platforms are not employers. On these domains, trust
        // employer details stated in the body before considering a display name.
        var isAtsDomain = IsRecruitmentPlatformDomain(domain);
        var fromBody = ExtractEmployerFromBody(body);
        if (!string.IsNullOrWhiteSpace(fromBody)) return CanonicalCompany(fromBody);

        // 3) A useful display name can identify the employer, but generic labels
        // such as Mail, Workday, Careers and No Reply are ignored.
        var display = System.Text.RegularExpressions.Regex.Match(from, @"^\s*([^<]+)\s*<");
        if (display.Success)
        {
            var candidate = display.Groups[1].Value.Trim(' ', '"', '\'');
            candidate = System.Text.RegularExpressions.Regex.Replace(candidate,
                @"(?i)\b(mail|no.?reply|careers?|recruitment|recruiting|talent|jobs?|hr|workday|notifications?|automated|do not reply)\b", " ");
            candidate = System.Text.RegularExpressions.Regex.Replace(candidate, @"\s+", " ").Trim(' ', '-', '|', ',', ':');
            if (candidate.Length >= 3 && !candidate.Contains('@') &&
                !System.Text.RegularExpressions.Regex.IsMatch(candidate,
                    @"(?i)^(notification|team|support|noreply|xbox|chatgpt)$"))
                return CanonicalCompany(candidate);
        }

        // 4) Only infer a company from a non-platform sender domain when it is
        // not a generic mail provider. Do not turn myworkday.com into Workday.
        if (!string.IsNullOrWhiteSpace(domain) && !isAtsDomain)
        {
            var labels = domain.Split('.', StringSplitOptions.RemoveEmptyEntries);
            var ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "mail", "email", "smtp", "send", "mg", "em", "e", "no-reply", "noreply",
                "notifications", "notification", "jobs", "careers", "career", "talent", "recruiting",
                "recruitment", "hr", "www", "com", "org", "net", "ie", "uk", "co", "eu", "io", "app"
            };
            var label = labels.FirstOrDefault(x => !ignored.Contains(x) && x.Length > 1);
            if (!string.IsNullOrWhiteSpace(label) && !IsGenericEmailProvider(label))
                return CanonicalCompany(label.Replace('-', ' ').Replace('_', ' '));
        }
        return "";
    }

    private static bool IsRecruitmentPlatformDomain(string domain)
    {
        if (string.IsNullOrWhiteSpace(domain)) return false;
        string[] platforms = ["myworkday.com", "myworkdayjobs.com", "workday.com", "greenhouse.io", "greenhouse-mail.io", "lever.co", "icims.com", "smartrecruiters.com", "successfactors.com", "taleo.net", "jobvite.com", "ashbyhq.com", "recruitee.com"];
        return platforms.Any(x => domain.Equals(x, StringComparison.OrdinalIgnoreCase) || domain.EndsWith("." + x, StringComparison.OrdinalIgnoreCase));
    }

    private static string ExtractEmployerFromBody(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "";
        var text = System.Net.WebUtility.HtmlDecode(body);
        text = System.Text.RegularExpressions.Regex.Replace(text, @"(?m)^\s*(?:from|to|cc|subject):.*$", " ");
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ");
        var patterns = new[]
        {
            @"(?i)thank you for applying to\s+(?<company>[A-Z][A-Za-z0-9& .'-]{1,55}?)(?:[,.;!]|\s+(?:for|regarding)\b)",
            @"(?i)your application (?:to|with)\s+(?<company>[A-Z][A-Za-z0-9& .'-]{1,55}?)(?:[,.;!]|\s+(?:for|has|was)\b)",
            @"(?i)(?:employer|company)\s*[:：]\s*(?<company>[A-Z][A-Za-z0-9& .'-]{1,55}?)(?:[,.;!]|\s{2,})",
            @"(?i)on behalf of\s+(?<company>[A-Z][A-Za-z0-9& .'-]{1,55}?)(?:[,.;!])",
            @"(?i)thank you for your interest in .{3,110}?\s+at\s+(?<company>[A-Z][A-Za-z0-9& .'-]{1,45}?)(?:\s+(?:we|you|in|on)|[,.;!])",
            @"(?i)application for .{3,110}?\s+at\s+(?<company>[A-Z][A-Za-z0-9& .'-]{1,45}?)(?:\s+(?:we|you|in|on)|[,.;!])",
            @"(?i)for the .{4,100}?\s+at\s+(?<company>[A-Z][A-Za-z0-9& .'-]{1,45}?)(?:\s+(?:we|you|in|on)|[,.;!])"
        };
        foreach (var pattern in patterns)
        {
            var match = System.Text.RegularExpressions.Regex.Match(text, pattern);
            if (!match.Success) continue;
            var value = match.Groups["company"].Value.Trim(' ', '-', ':', ',');
            value = System.Text.RegularExpressions.Regex.Replace(value, @"(?i)\s+(?:for the|for your|for|position|role)$", "").Trim();
            if (value.Length >= 2 && value.Length <= 55 &&
                !System.Text.RegularExpressions.Regex.IsMatch(value, @"(?i)^(position|role|opportunity|company|workday|the team)$"))
                return value;
        }
        return "";
    }

    private static string CompanyFromDomain(string domain)
    {
        // Match known employer domains before generic subdomain parsing.
        var known = new (string Suffix, string Company)[]
        {
            ("amazon.jobs", "Amazon"), ("amazon.com", "Amazon"), ("amazon.co.uk", "Amazon"),
            ("openai.com", "OpenAI"),
            ("stripe.com", "Stripe"), ("stripe.network", "Stripe"),
            ("qualcomm.com", "Qualcomm"),
            ("g-p.com", "Globalization Partners"), ("globalization-partners.com", "Globalization Partners"),
            ("globalizationpartners.com", "Globalization Partners"),
            ("gm.com", "General Motors"), ("generalmotors.com", "General Motors"),
            ("careers.gm.com", "General Motors"),
            ("mongodb.com", "MongoDB"), ("ey.com", "EY"), ("deloitte.com", "Deloitte"),
            ("deloitte.ie", "Deloitte"), ("google.com", "Google"), ("googlemail.com", "Google"),
            ("microsoft.com", "Microsoft"), ("apple.com", "Apple"), ("intel.com", "Intel"),
            ("qualcomm.com", "Qualcomm"), ("stripe.com", "Stripe"), ("hubspot.com", "HubSpot"),
            ("servicenow.com", "ServiceNow"), ("autodesk.com", "Autodesk"), ("ibm.com", "IBM"),
            ("oracle.com", "Oracle"), ("salesforce.com", "Salesforce"), ("accenture.com", "Accenture"),
            ("meta.com", "Meta"), ("facebook.com", "Meta"), ("netflix.com", "Netflix"),
            ("spotify.com", "Spotify"), ("tiktok.com", "TikTok"), ("bytedance.com", "ByteDance"),
            ("linkedin.com", "LinkedIn"), ("paypal.com", "PayPal"), ("adobe.com", "Adobe"),
            ("cisco.com", "Cisco"), ("hp.com", "HP"), ("hpe.com", "HPE"),
            ("arista.com", "Arista Networks"), ("qualtrics.com", "Qualtrics"),
            ("quantum.com", "Quantum"), ("servicenow.com", "ServiceNow"),
            ("pwc.com", "PwC"), ("kpmg.com", "KPMG"), ("jpmorgan.com", "JPMorgan"),
            ("goldmansachs.com", "Goldman Sachs"), ("workday.com", "")
        };
        foreach (var item in known)
            if (domain.Equals(item.Suffix, StringComparison.OrdinalIgnoreCase) ||
                domain.EndsWith("." + item.Suffix, StringComparison.OrdinalIgnoreCase))
                return item.Company;
        return "";
    }

    private static bool IsGenericEmailProvider(string label) =>
        new[] { "gmail", "googlemail", "outlook", "hotmail", "live", "yahoo", "icloud", "aol", "protonmail", "fastmail" }
            .Contains(label, StringComparer.OrdinalIgnoreCase);

    private static string CanonicalCompany(string value)
    {
        var normalized = System.Text.RegularExpressions.Regex.Replace(value.Trim(), @"\s+", " ");
        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["amazon web services"] = "Amazon", ["aws"] = "Amazon", ["mongodb"] = "MongoDB",
            ["ernst & young"] = "EY", ["ernst and young"] = "EY", ["ey gds"] = "EY",
            ["globalization partners"] = "Globalization Partners", ["g-p"] = "Globalization Partners", ["gp"] = "Globalization Partners",
            ["general motors"] = "General Motors", ["gm"] = "General Motors",
            ["myworkday"] = "Workday", ["workday"] = "Workday"
        };
        return aliases.TryGetValue(normalized, out var canonical) ? canonical : normalized;
    }

    private static string? ExtractRole(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        // Gmail can return HTML-derived text with irregular whitespace. Normalize it
        // before applying role patterns, while retaining line breaks as boundaries.
        var text = System.Net.WebUtility.HtmlDecode(body);
        text = System.Text.RegularExpressions.Regex.Replace(text, @"[ \t\u00A0]+", " ");
        var patterns = new[]
        {
            @"(?i)\b(?:applying|applied)\s+for\s+(?:the\s+)?(?<role>[^\r\n.!?]{5,130}?)(?:\s+position\b|\s+role\b|[,.!\r\n])",
            @"(?i)\bapplication\s+for\s+(?:the\s+)?(?<role>[^\r\n.!?]{5,130}?)(?:\s+position\b|\s+role\b|[,.!\r\n])",
            @"(?i)\b(?:job|position)\s+title\s*[:：]\s*(?<role>[^\r\n.!?]{5,130})",
            @"(?i)\byou\s+applied\s+for\s+(?:the\s+)?(?<role>[^\r\n.!?]{5,130}?)(?:[,.!\r\n])",
            @"(?i)\bthank you for your interest in\s+(?:our\s+)?(?<role>[^\r\n.!?]{5,130}?)(?:\s+position\b|\s+role\b|[,.!\r\n])",
            @"(?i)\b(?:position|role|job title)\s+(?:of|as|for|title is|:)\s*(?<role>[^\r\n.!?]{5,130}?)(?:[,.!\r\n])",
            @"(?i)\bfor\s+the\s+(?<role>[A-Z][^\r\n.!?]{5,120}?)\s+(?:position|role)\b",
            @"(?i)\b(?:re:|regarding)\s+your\s+application\s+for\s+(?:the\s+)?(?<role>[^\r\n.!?]{5,130}?)(?:[,.!\r\n])",
            @"(?i)\bwe(?:'|’)re\s+pleased\s+to\s+invite\s+you\s+to\s+(?:an?\s+)?(?:interview|assessment)\s+for\s+(?:the\s+)?(?<role>[^\r\n.!?]{5,130}?)(?:[,.!\r\n])"
        };
        foreach (var pattern in patterns)
        {
            var match = System.Text.RegularExpressions.Regex.Match(text, pattern);
            if (!match.Success) continue;
            var role = match.Groups["role"].Value.Trim(' ', '-', ':', ',');
            role = System.Text.RegularExpressions.Regex.Replace(role,
                @"(?i)\s+(?:at|with)\s+[A-Z][A-Za-z0-9& .'-]{2,45}$", "");
            role = System.Text.RegularExpressions.Regex.Replace(role,
                @"(?i)\s+(?:in|based in)\s+(?:Dublin|Cork|Galway|Limerick|London|Belfast|Manchester|Edinburgh|Remote)$", "");
            role = System.Text.RegularExpressions.Regex.Replace(role,
                @"\s+\((?:Dublin|Cork|Galway|Limerick|London|Belfast|Manchester|Edinburgh)\)$", "").Trim();
            if (role.Length >= 5 && role.Length <= 130 &&
                !System.Text.RegularExpressions.Regex.IsMatch(role,
                    @"(?i)^(us|you|your application|the opportunity|our company|this position)$"))
                return role;
        }
        return null;
    }

    private static string ReadText(MessagePart? part)
    {
        var plain = ReadMimePart(part, "text/plain");
        if (!string.IsNullOrWhiteSpace(plain)) return plain;
        var html = ReadMimePart(part, "text/html");
        if (!string.IsNullOrWhiteSpace(html))
        {
            html = System.Text.RegularExpressions.Regex.Replace(html, "(?i)<br\\s*/?>|</p>|</div>|</tr>", "\n");
            html = System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", " ");
            return System.Net.WebUtility.HtmlDecode(html).Trim();
        }
        return "";
    }

    private static string ReadMimePart(MessagePart? part, string mimeType)
    {
        if (part is null) return "";
        if (part.MimeType?.Equals(mimeType, StringComparison.OrdinalIgnoreCase) == true && !string.IsNullOrWhiteSpace(part.Body?.Data))
        {
            var normalized = part.Body.Data.Replace('-', '+').Replace('_', '/');
            normalized = normalized.PadRight(normalized.Length + (4 - normalized.Length % 4) % 4, '=');
            try { return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(normalized)); } catch { return ""; }
        }
        foreach (var child in part.Parts ?? [])
        {
            var value = ReadMimePart(child, mimeType);
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        return "";
    }
}
