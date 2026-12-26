namespace Patchbay.Data;

/// <summary>
/// A made-up company so the app has something to show. History is created through the real
/// services with a clock we can move, so it follows the same rules as live tickets.
/// </summary>
public static class DemoData
{
    public const string Password = "Patchbay-demo-1";
    public const string AdminEmail = "priya@larkfield.example", AgentEmail = "tom@larkfield.example", StaffEmail = "ella@larkfield.example";

    private sealed class MovableClock(DateTime now) : TimeProvider
    {
        public DateTime Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
    }

    private sealed record Problem(string Title, string Description, int Category, Level Impact, Level Urgency, string Reply, string Fix, string Tag, AssetKind? Kind = null);

    public static void Fill(Db db) => db.Transaction(() =>
    {
        var real = DateTime.UtcNow;
        var clock = new MovableClock(real.AddDays(-120));
        var random = new Random(48);
        var audit = new AuditService(db, clock);
        var users = new UserService(db, audit, clock);
        var settings = new SettingsService(db, audit);
        var notify = new NotificationService(db, new DataPaths(""), new LiveUpdates(), clock, new EmailOptions());
        var tickets = new TicketService(db, settings, notify, users, clock);
        var assets = new AssetService(db, audit, clock);
        var articles = new ArticleService(db, clock);

        long Add(string name, string dept, Role role = Role.Staff) =>
            users.Create(name, $"{name.Split(' ')[0].ToLowerInvariant()}@larkfield.example", role, dept, Password, false);

        var admin = Add("Priya Nair", "IT", Role.Admin);
        var agents = new[] { Add("Tom Ashworth", "IT", Role.Agent), Add("Leila Haddad", "IT", Role.Agent), admin };
        var ella = Add("Ella Brookes", "Sales");
        var staff = new List<long> { ella };
        foreach (var (name, dept) in new[]
        {
            ("Marcus Reid", "Sales"), ("Hannah Cole", "Finance"), ("Owen Pritchard", "Finance"), ("Sofia Marin", "Design"), ("Jack Tunnicliffe", "Kiln floor"),
            ("Grace Okafor", "HR"), ("Daniel Wu", "Design"), ("Ruth Salt", "Warehouse"), ("Imran Aziz", "Warehouse"), ("Beth Colclough", "Kiln floor"), ("Noah Fielding", "Sales")
        }) staff.Add(Add(name, dept));

        settings.SaveGeneral("Larkfield Ceramics", new TimeOnly(8, 0), new TimeOnly(18, 0), [1, 2, 3, 4, 5], admin);

        // ---------- Equipment ----------
        var today = DateOnly.FromDateTime(DateTime.Now);
        var owned = new Dictionary<long, long>();
        long Item(string tag, string name, AssetKind kind, AssetStatus status, string location, long? owner, int boughtDaysAgo, int warrantyYears) => assets.Save(new Asset
        {
            Tag = tag, Name = name, Kind = kind, Status = status, Location = location, OwnerId = owner,
            Serial = string.Concat(Enumerable.Range(0, 7).Select(_ => "BCDFGHJKLMNPQRSTVWXZ23456789"[random.Next(28)])),
            PurchasedOn = today.AddDays(-boughtDaysAgo), WarrantyUntil = today.AddDays(-boughtDaysAgo).AddYears(warrantyYears)
        }, admin);

        string[] laptops = ["Dell Latitude 5450", "Lenovo ThinkPad T14", "HP EliteBook 840"];
        var n = 1;
        foreach (var person in staff.Concat(agents))
        {
            owned[person] = Item($"LAP-{n:000}", laptops[n % 3], AssetKind.Laptop, AssetStatus.InUse, n % 4 == 0 ? "Warehouse office" : "Head office", person, 200 + n * 61, 3);
            n++;
        }
        for (var i = 1; i <= 8; i++) Item($"MON-{i:000}", "Dell 27 inch monitor", AssetKind.Monitor, AssetStatus.InUse, "Head office", staff[i], 300 + i * 40, 3);
        Item("LAP-090", laptops[0], AssetKind.Laptop, AssetStatus.InStock, "IT cupboard", null, 40, 3);
        Item("LAP-091", laptops[0], AssetKind.Laptop, AssetStatus.InStock, "IT cupboard", null, 40, 3);
        Item("LAP-012X", laptops[2], AssetKind.Laptop, AssetStatus.Retired, "IT cupboard", null, 1900, 3);
        var printer = Item("PRN-001", "HP LaserJet M507", AssetKind.Printer, AssetStatus.InUse, "Head office, first floor", null, 1040, 3);
        Item("PRN-002", "Zebra ZD421 label printer", AssetKind.Printer, AssetStatus.InRepair, "Warehouse", null, 610, 2);
        var accessPoint = Item("NET-001", "Ubiquiti U6 Pro access point", AssetKind.Network, AssetStatus.InUse, "Warehouse", null, 420, 2);
        Item("NET-002", "Cisco CBS350 48-port switch", AssetKind.Network, AssetStatus.InUse, "Comms room", null, 900, 5);
        Item("SRV-001", "Dell PowerEdge T350 file server", AssetKind.Server, AssetStatus.InUse, "Comms room", null, 1020, 3);
        Item("PHN-001", "Samsung Galaxy A55", AssetKind.Phone, AssetStatus.InUse, "Sales", ella, 160, 2);

        // ---------- Tickets ----------
        Problem[] problems =
        [
            new("Laptop won't connect to the meeting room screen", "I plugged the HDMI cable into my laptop but the screen in meeting room 2 says **No signal**. It worked last week.", 1, Level.Low, Level.Medium, "Thanks for reporting this. Can you press Windows and P together, then choose Duplicate, and tell me what happens?", "Display mode was set to PC screen only. Switched it to Duplicate and replaced a loose HDMI adapter.", "display", AssetKind.Laptop),
            new("Printer on the first floor prints blank pages", "Every page from the first floor printer comes out blank. I've turned it off and on.", 1, Level.Medium, Level.Medium, "I'm going to take a look at the printer now. Please use the ground floor one for the moment.", "Toner seal had not been removed from the new cartridge. Removed it and printed a test page.", "printer", AssetKind.Printer),
            new("Laptop battery only lasts 30 minutes", "My battery used to last all day. Now it's flat after half an hour away from the charger.", 1, Level.Low, Level.Low, "I've run a battery report and the battery has lost most of its capacity. I'll order a new one.", "Battery health was at 38%. Replaced it under warranty.", "battery", AssetKind.Laptop),
            new("Keyboard keys are sticking", "The E and space keys stick after a small tea accident.", 1, Level.Low, Level.Medium, "Please turn the laptop off and bring it to the IT office. We'll lend you another one.", "Keyboard replaced. Lent a spare laptop for one day.", "keyboard", AssetKind.Laptop),
            new("Excel closes when I open the stock report", "Excel closes with no message when I open `stock-report.xlsx`. Other files are fine.", 2, Level.Low, Level.Medium, "Can you hold Ctrl while you open Excel to start it in safe mode, then try the file again?", "An old add-in was crashing Excel. Disabled it and updated Office.", "office"),
            new("Need Adobe Photoshop installed", "I've moved to the design team and need Photoshop. Sofia said she approves.", 2, Level.Low, Level.Low, "I've asked for a licence and will install it remotely when it arrives.", "Licence assigned and Photoshop installed.", "install"),
            new("Teams microphone isn't working", "Nobody can hear me in Teams calls. The microphone works in the Voice Recorder app.", 2, Level.Low, Level.High, "In Teams, open Settings, then Devices. Which microphone is selected there?", "Teams was using the docking station input. Selected the headset instead.", "teams"),
            new("Windows update stuck at 35%", "My laptop has shown 35% for over two hours.", 2, Level.Low, Level.High, "Leave it plugged in for now. I'll come over and check it.", "Cleared the update cache and ran the update again. It installed normally.", "windows"),
            new("Locked out of my account", "I typed my password wrong a few times and now it says my account is locked.", 3, Level.Low, Level.High, "I'll unlock it now. Did you change your password recently, perhaps on your phone?", "Account unlocked. An old password saved on the phone was causing the lockouts, so we updated it.", "password"),
            new("Can't open the Finance shared folder", "It says I don't have permission to open the Finance folder. I need it for month end.", 3, Level.Low, Level.Medium, "I need approval from the Finance manager first. I've emailed them.", "Approved by the Finance manager. Added to the Finance-Read group.", "permissions"),
            new("New starter needs an account", "We have a new starter on Monday in Sales. They need email, Teams and the CRM.", 3, Level.Low, Level.Medium, "Thanks for the notice. Can you send me their full name and start date?", "Account, mailbox and licences set up. Laptop is ready to collect.", "new-starter"),
            new("Lost my phone with the authenticator app", "I've lost my phone so I can't get the sign-in codes.", 3, Level.Low, Level.High, "I'll call you to check it's you, then reset it. Was it a company phone?", "Identity checked by phone. Reset the sign-in method and signed out all sessions.", "mfa"),
            new("Wi-Fi keeps dropping in the warehouse", "Everyone's scanners lose Wi-Fi near bay 4, several times an hour.", 4, Level.Medium, Level.High, "I can see the access point near bay 4 restarting. I'm on my way to check it.", "Access point had a damaged network cable. Replaced the cable and it has been stable since.", "wifi", AssetKind.Network),
            new("No internet at head office", "Nobody at head office can open any website.", 4, Level.High, Level.High, "We're working on this now and have called the internet provider.", "Provider fault. Moved to the backup line, then back when the main one was restored.", "outage"),
            new("Shared drive is very slow", "Opening files on the S drive takes over a minute.", 4, Level.Medium, Level.Medium, "Is it slow for all files, or only large ones?", "File server disk was almost full. Cleared old backups and set up a disk space alert.", "server", AssetKind.Server),
            new("Not receiving emails from one customer", "A customer says they've sent me three emails. I've checked my junk folder and nothing is there.", 5, Level.Low, Level.Medium, "Can you give me the customer's email address? I'll check the mail filter.", "Messages were held by the spam filter. Released them and allowed the sender's domain.", "outlook"),
            new("Outlook keeps asking for my password", "Outlook asks for my password every few minutes, even though it's correct.", 5, Level.Low, Level.Medium, "Please close Outlook completely, then open it again and tell me if it still asks.", "Removed the old saved password from Credential Manager.", "outlook"),
            new("Access to the orders mailbox", "Please add me to the shared orders mailbox while Marcus is on holiday.", 5, Level.Low, Level.Low, "I'll add you today. It can take up to an hour to appear.", "Added to the shared mailbox.", "mailbox"),
            new("Second monitor isn't detected", "My second monitor went black this morning and Windows only shows one screen.", 1, Level.Low, Level.Low, "Can you unplug the monitor cable at both ends, wait ten seconds and plug it back in?", "The cable had failed. Replaced it with a new DisplayPort cable.", "display", AssetKind.Laptop),
            new("Laptop gets very hot and loud", "The fan runs all day and the bottom of the laptop is too hot to touch.", 1, Level.Low, Level.Medium, "Please use it on a hard surface for now. I'd like to look at what's using the processor.", "Cleaned dust out of the fan and stopped a stuck update process.", "overheating", AssetKind.Laptop),
            new("Label printer skips every other label", "The label printer leaves a blank label after each one, so we're wasting a roll a day.", 1, Level.Medium, Level.Medium, "It sounds like the label size setting is wrong. I'll come down and check it.", "Recalibrated the label sensor and set the correct label size.", "printer"),
            new("PDF files open in the wrong program", "Every PDF opens in the browser instead of Adobe Reader.", 2, Level.Low, Level.Low, "Right-click a PDF, choose Open with, then Choose another app. Is Adobe Reader in the list?", "Set Adobe Reader as the default app for PDF files.", "windows"),
            new("Kiln schedule app says licence expired", "The kiln schedule app won't open. It says the licence ended yesterday.", 2, Level.Medium, Level.High, "I've contacted the supplier for a new licence key and marked this as urgent.", "Renewed the licence and entered the new key on all three computers.", "licence"),
            new("OneDrive isn't syncing my files", "The OneDrive icon has a red cross and my files from yesterday aren't online.", 2, Level.Low, Level.Medium, "Select the OneDrive icon near the clock. What message does it show?", "One file name was too long, which stopped the sync. Renamed it and everything uploaded.", "onedrive"),
            new("Remove access for someone who left", "Daniel's contractor finished on Friday. Please close their account and get the laptop back.", 3, Level.Low, Level.Medium, "I've disabled the account now. Do you know where the laptop is?", "Account disabled, sessions signed out and mailbox passed to the manager. Laptop returned to stock.", "leaver"),
            new("Need access to the design archive", "I need to open the 2024 tile designs, but the archive folder isn't in my list.", 3, Level.Low, Level.Low, "I'll ask the design manager to approve this.", "Approved. Added to the Design-Archive group.", "permissions"),
            new("Visitors can't join the guest Wi-Fi", "We have customers in all day and the guest Wi-Fi password doesn't work.", 4, Level.Medium, Level.Medium, "The password changes every morning. I'll check that reception has today's one.", "Reception had yesterday's password. Set up a daily email with the new one.", "wifi"),
            new("Card machine in the shop keeps going offline", "The card machine lost its connection three times this morning and we had to turn customers away.", 4, Level.Medium, Level.High, "I'm looking at the shop's network now. Is it on Wi-Fi or a cable?", "Moved the card machine from Wi-Fi to a network cable.", "network"),
            new("Calendar invites show the wrong time", "Meetings with our supplier in Italy show an hour early in my calendar.", 5, Level.Low, Level.Low, "Can you open Outlook's calendar settings and tell me which time zone is selected?", "Time zone was set to Rome. Changed it to London.", "calendar"),
            new("Mailbox is almost full", "Outlook warns me that my mailbox is 98% full and I'm worried I'll miss emails.", 5, Level.Low, Level.Medium, "I can turn on the online archive for you. It moves older emails but you can still search them.", "Turned on the online archive and moved emails older than two years.", "outlook"),
            new("Left my work phone on the train", "I left my work phone on the 17:12 from Stafford. It has my email on it.", 6, Level.Low, Level.High, "I'm locking the phone remotely now. Please tell the train company too.", "Phone locked and wiped remotely. SIM blocked and a replacement issued.", "lost-device"),
            new("Pop-up says my computer has a virus", "A page is telling me to call a number because my computer is infected. I haven't called.", 6, Level.Low, Level.High, "Don't call the number. Please leave the page open and I'll connect to your computer.", "It was a fake warning from a website. Closed the browser, ran a full scan and found nothing.", "scam"),
            new("Suspicious email asking for my password", "I got an email saying my mailbox is full with a link to sign in. I have not clicked it.", 6, Level.Medium, Level.High, "Good spot, and thank you for not clicking. Please don't delete it yet.", "Confirmed as phishing. Blocked the sender and removed the email from all mailboxes. Nobody had signed in.", "phishing")
        ];

        var everyday = problems.Where(p => p.Impact != Level.High).ToArray();
        var openProblems = everyday.ToArray();
        random.Shuffle(openProblems);

        const int history = 190;
        const int stillOpen = 27; // the newest ones stay open, so there is a live queue to work on
        var hours = settings.Hours;
        var starts = new List<DateTime>();
        while (starts.Count < history - stillOpen)
        {
            var at = real.AddDays(-1.5 - random.NextDouble() * 88);
            // Tickets come in during working hours.
            if (hours.MinutesBetween(at, at.AddMinutes(1)) > 0.9) starts.Add(at);
        }
        starts.Sort();
        for (var i = 0; i < history; i++)
        {
            var open = i >= history - stillOpen;
            // Every open ticket is a different problem, so the live queue looks real.
            var p = open ? openProblems[i - (history - stillOpen)] : problems[random.Next(problems.Length)];
            if (!open && p.Impact == Level.High && random.Next(3) > 0) p = everyday[random.Next(everyday.Length)];
            // Spread the open queue over recent working hours so some targets are close and a few are missed.
            clock.Now = open ? OpenTime(i - (history - stillOpen)) : starts[i];
            // A few are timed to be almost due.
            if (open && i % 9 == 0) clock.Now = Back(settings.Target(PriorityRules.From(p.Impact, p.Urgency)).ResolveMinutes - 70);
            var requester = i % 9 == 0 || i == history - 3 ? ella : staff[random.Next(staff.Count)];
            long? asset = p.Kind switch { AssetKind.Laptop => owned[requester], AssetKind.Printer => printer, AssetKind.Network => accessPoint, _ => null };
            var who = users.Find(requester)!;
            // Equipment nobody owns is linked by the IT team afterwards.
            var id = tickets.Create(new NewTicket(p.Title, p.Description, p.Category, p.Impact, p.Urgency, requester, p.Kind == AssetKind.Laptop ? asset : null), who);
            var agent = users.Find(agents[random.Next(10) switch { < 5 => 0, < 8 => 1, _ => 2 }])!;
            var target = settings.Target(PriorityRules.From(p.Impact, p.Urgency));

            void Later(double workingMinutes) { var next = hours.Add(clock.Now, workingMinutes); clock.Now = next < real ? next : real.AddSeconds(-30); }

            if (open && i >= history - 9) continue; // brand new, nobody has picked it up yet
            Later(3 + random.NextDouble() * target.ResponseMinutes * .7);
            tickets.EditDetails(id, p.Impact, p.Urgency, p.Category, asset, p.Tag, agent);
            tickets.Assign(id, agent.Id, agent);
            tickets.Reply(id, agent, p.Reply, false, 5 + random.Next(3) * 5);

            if (open)
            {
                if (i % 4 == 0) { tickets.SetStatus(id, TicketStatus.Waiting, agent); }
                else if (i % 4 == 1) tickets.Reply(id, agent, "Checked the event log. Nothing unusual before the fault, so I'm testing with a second machine.", true, 15);
                continue;
            }
            if (random.Next(3) == 0)
            {
                tickets.SetStatus(id, TicketStatus.Waiting, agent);
                Later(30 + random.Next(300));
                tickets.Reply(id, who, "I've just tried that. It's better, but it still happens sometimes.", false);
            }
            var late = random.Next(100) < 11;
            Later(target.ResolveMinutes * (late ? 1.1 + random.NextDouble() * .5 : .1 + random.NextDouble() * .5));
            tickets.SetStatus(id, TicketStatus.Resolved, agent, p.Fix);
            if (random.Next(100) < 55)
            {
                Later(20 + random.Next(200));
                var stars = late ? 2 + random.Next(2) : random.Next(10) < 7 ? 5 : 4;
                tickets.Rate(id, stars, stars == 5 ? "Fixed quickly, thank you." : late ? "It got fixed but I waited a while." : "", who);
                tickets.SetStatus(id, TicketStatus.Closed, who);
            }
        }

        // Newest tickets are minutes old, the oldest about four working days.
        DateTime OpenTime(int k) => Back(Math.Pow((stillOpen - k) / (double)stillOpen, 1.8) * 2400 + 2);

        DateTime Back(double workingMinutes)
        {
            var at = real;
            while (workingMinutes > 0)
            {
                var step = at.AddMinutes(-5);
                if (hours.MinutesBetween(step, at) > 0) workingMinutes -= 5;
                at = step;
            }
            return at;
        }

        clock.Now = real;
        tickets.CloseOldResolved();
        db.Execute("UPDATE tickets SET overdue_alerted = 1 WHERE due_at < @real", new { real });
        db.Execute("UPDATE notifications SET is_read = 1 WHERE id NOT IN (SELECT id FROM notifications n2 WHERE n2.user_id = notifications.user_id ORDER BY id DESC LIMIT 3)");
        db.Execute("DELETE FROM notifications WHERE created_at < @old", new { old = real.AddDays(-14) });

        // ---------- Saved replies and guides ----------
        settings.SaveCannedReply(null, "Ask for a screenshot", "Could you send me a screenshot of the message you see? On Windows, press Windows, Shift and S together, then paste it here.");
        settings.SaveCannedReply(null, "Restart and try again", "Please restart your computer and try once more. If it still happens, tell me what you see and I'll look into it.");
        settings.SaveCannedReply(null, "Waiting for approval", "I've asked your manager to approve this. I'll carry on as soon as they reply.");
        settings.SaveCannedReply(null, "Ready to collect", "This is ready for you to collect from the IT office, Monday to Friday, 08:00 to 18:00.");

        foreach (var (days, a) in Guides(random))
        {
            clock.Now = real.AddDays(-days);
            var id = articles.Save(a, agents[random.Next(3)]);
            foreach (var person in staff.Take(3 + random.Next(8))) if (a.Audience == Audience.Everyone) articles.Vote(id, random.Next(8) > 0, users.Find(person)!);
            db.Execute("UPDATE articles SET views = @views WHERE id = @id", new { id, views = 12 + random.Next(140) });
        }
    });

    private static IEnumerable<(int DaysAgo, Article Article)> Guides(Random _) =>
    [
        (80, new Article { Title = "Connect to the office Wi-Fi", CategoryId = 4, Summary = "Join the staff network on a laptop or phone.", Body = "## On a laptop\n1. Select the network icon near the clock.\n2. Choose **Larkfield-Staff**.\n3. Sign in with your work email and password.\n\n## On a phone\n1. Open **Settings**, then **Wi-Fi**.\n2. Choose **Larkfield-Staff** and sign in the same way.\n\n> Visitors should use Larkfield-Guest. Reception has the password for the day.\n\n## If it won't connect\n- Forget the network and join again.\n- Check that you changed your saved password if you recently chose a new one." }),
        (64, new Article { Title = "Unlock your account or reset your password", CategoryId = 3, Summary = "What to do after too many wrong passwords.", Body = "Your account locks for 15 minutes after 5 wrong passwords.\n\n1. Wait 15 minutes, then try again slowly.\n2. If you've forgotten it, choose **Forgot password** on the sign-in page.\n3. Update the password on your phone too. An old one saved there can lock you out again.\n\nStill stuck? Raise a ticket and choose *Account and access*." }),
        (51, new Article { Title = "Spot and report a phishing email", CategoryId = 6, Summary = "Check a suspicious email and report it safely.", Body = "## Warning signs\n- It asks for your password or payment details.\n- It says you must act right now.\n- The sender's address doesn't match the company name.\n\n## What to do\n1. Don't select any links or open attachments.\n2. Raise a ticket and choose *Security*.\n3. Keep the email until the IT team has seen it.\n\n**Already clicked?** Tell us straight away. You won't be in trouble, and quick reports limit the damage." }),
        (40, new Article { Title = "Use the meeting room screens", CategoryId = 1, Summary = "Show your laptop on the big screen.", Body = "1. Turn the screen on and choose **HDMI 1** with the remote.\n2. Plug in the cable on the table.\n3. Press **Windows + P** and choose **Duplicate**.\n\n## If you see No signal\n- Unplug the cable, wait five seconds and plug it back in.\n- Try the other HDMI port on the screen." }),
        (33, new Article { Title = "Fix sound and microphone problems in Teams", CategoryId = 2, Summary = "Make sure Teams is using the right headset.", Body = "1. In Teams, open **Settings**, then **Devices**.\n2. Choose your headset for both **Speaker** and **Microphone**.\n3. Select **Make a test call**.\n\nIf the microphone still doesn't work, open Windows **Settings**, then **Privacy & security**, then **Microphone**, and allow Teams to use it." }),
        (20, new Article { Title = "Add a shared mailbox to Outlook", CategoryId = 5, Summary = "Open a team mailbox next to your own.", Body = "Once the IT team gives you access, the mailbox appears by itself within an hour.\n\nIf it doesn't:\n1. Close Outlook completely.\n2. Open it again and wait a few minutes.\n3. Look under your own folders for the new mailbox." }),
        (14, new Article { Title = "Set up a new starter", CategoryId = 3, Audience = Audience.ItTeam, Summary = "The IT team's checklist for a new employee.", Body = "## Before the first day\n1. Create the user in Active Directory, in the correct department OU.\n2. Add the department groups.\n3. Assign a Microsoft 365 licence.\n4. Prepare a laptop from stock and update its owner in **Equipment**.\n\n```\nNew-ADUser -Name \"Sam Lee\" -SamAccountName slee -Path \"OU=Sales,DC=larkfield,DC=example\"\nAdd-ADGroupMember -Identity \"Sales\" -Members slee\n```\n\n## On the first day\n- Help them sign in and set up the authenticator app.\n- Show them how to raise a ticket." })
    ];
}
