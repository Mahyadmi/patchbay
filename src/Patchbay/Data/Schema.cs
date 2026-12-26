namespace Patchbay.Data;

/// <summary>Creates and upgrades the database. Each entry runs once, in order.</summary>
public static class Schema
{
    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE users (
            id INTEGER PRIMARY KEY,
            name TEXT NOT NULL,
            email TEXT NOT NULL UNIQUE COLLATE NOCASE,
            password_hash TEXT NOT NULL,
            role TEXT NOT NULL,
            department TEXT NOT NULL DEFAULT '',
            is_active INTEGER NOT NULL DEFAULT 1,
            must_change_password INTEGER NOT NULL DEFAULT 0,
            security_stamp TEXT NOT NULL,
            failed_logins INTEGER NOT NULL DEFAULT 0,
            locked_until TEXT,
            last_login_at TEXT,
            created_at TEXT NOT NULL
        );
        CREATE TABLE categories (
            id INTEGER PRIMARY KEY,
            name TEXT NOT NULL UNIQUE COLLATE NOCASE,
            icon TEXT NOT NULL,
            hint TEXT NOT NULL DEFAULT '',
            is_active INTEGER NOT NULL DEFAULT 1
        );
        CREATE TABLE sla_targets (
            priority TEXT PRIMARY KEY,
            response_minutes INTEGER NOT NULL,
            resolve_minutes INTEGER NOT NULL
        );
        CREATE TABLE settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE assets (
            id INTEGER PRIMARY KEY,
            tag TEXT NOT NULL UNIQUE COLLATE NOCASE,
            name TEXT NOT NULL,
            kind TEXT NOT NULL,
            status TEXT NOT NULL,
            serial TEXT NOT NULL DEFAULT '',
            location TEXT NOT NULL DEFAULT '',
            owner_id INTEGER REFERENCES users(id),
            purchased_on TEXT,
            warranty_until TEXT,
            notes TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL
        );
        CREATE TABLE tickets (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            title TEXT NOT NULL,
            description TEXT NOT NULL,
            status TEXT NOT NULL,
            impact TEXT NOT NULL,
            urgency TEXT NOT NULL,
            priority TEXT NOT NULL,
            category_id INTEGER NOT NULL REFERENCES categories(id),
            requester_id INTEGER NOT NULL REFERENCES users(id),
            assignee_id INTEGER REFERENCES users(id),
            asset_id INTEGER REFERENCES assets(id),
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL,
            respond_by TEXT NOT NULL,
            responded_at TEXT,
            due_at TEXT NOT NULL,
            waiting_since TEXT,
            resolved_at TEXT,
            closed_at TEXT,
            resolution TEXT NOT NULL DEFAULT '',
            rating INTEGER,
            rating_comment TEXT NOT NULL DEFAULT '',
            overdue_alerted INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_tickets_status ON tickets(status, due_at);
        CREATE INDEX ix_tickets_requester ON tickets(requester_id);
        CREATE INDEX ix_tickets_assignee ON tickets(assignee_id);
        CREATE INDEX ix_tickets_created ON tickets(created_at);
        CREATE TABLE ticket_tags (
            ticket_id INTEGER NOT NULL REFERENCES tickets(id) ON DELETE CASCADE,
            tag TEXT NOT NULL COLLATE NOCASE,
            PRIMARY KEY (ticket_id, tag)
        );
        CREATE TABLE ticket_events (
            id INTEGER PRIMARY KEY,
            ticket_id INTEGER NOT NULL REFERENCES tickets(id) ON DELETE CASCADE,
            user_id INTEGER REFERENCES users(id),
            kind TEXT NOT NULL,
            body TEXT NOT NULL,
            minutes_spent INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL
        );
        CREATE INDEX ix_events_ticket ON ticket_events(ticket_id, id);
        CREATE TABLE attachments (
            id INTEGER PRIMARY KEY,
            ticket_id INTEGER NOT NULL REFERENCES tickets(id) ON DELETE CASCADE,
            event_id INTEGER REFERENCES ticket_events(id),
            file_name TEXT NOT NULL,
            stored_name TEXT NOT NULL,
            size_bytes INTEGER NOT NULL,
            created_at TEXT NOT NULL
        );
        CREATE INDEX ix_attachments_ticket ON attachments(ticket_id);
        CREATE TABLE articles (
            id INTEGER PRIMARY KEY,
            title TEXT NOT NULL,
            summary TEXT NOT NULL,
            body TEXT NOT NULL,
            category_id INTEGER NOT NULL REFERENCES categories(id),
            audience TEXT NOT NULL,
            author_id INTEGER NOT NULL REFERENCES users(id),
            views INTEGER NOT NULL DEFAULT 0,
            updated_at TEXT NOT NULL
        );
        CREATE TABLE article_votes (
            article_id INTEGER NOT NULL REFERENCES articles(id) ON DELETE CASCADE,
            user_id INTEGER NOT NULL REFERENCES users(id),
            helpful INTEGER NOT NULL,
            PRIMARY KEY (article_id, user_id)
        );
        CREATE TABLE canned_replies (
            id INTEGER PRIMARY KEY,
            title TEXT NOT NULL,
            body TEXT NOT NULL
        );
        CREATE TABLE notifications (
            id INTEGER PRIMARY KEY,
            user_id INTEGER NOT NULL REFERENCES users(id),
            text TEXT NOT NULL,
            url TEXT NOT NULL,
            is_read INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL
        );
        CREATE INDEX ix_notifications_user ON notifications(user_id, is_read);
        CREATE TABLE audit_log (
            id INTEGER PRIMARY KEY,
            user_id INTEGER REFERENCES users(id),
            action TEXT NOT NULL,
            detail TEXT NOT NULL,
            created_at TEXT NOT NULL
        );
        INSERT INTO sla_targets VALUES ('Critical', 15, 240), ('High', 60, 480), ('Medium', 240, 1440), ('Low', 480, 3000);
        INSERT INTO settings VALUES ('company', 'My company'), ('day_start', '08:00'), ('day_end', '18:00'), ('work_days', '1,2,3,4,5');
        INSERT INTO categories (name, icon, hint) VALUES
            ('Hardware', 'laptop', 'Laptops, screens, docks and printers'),
            ('Software', 'app-window', 'Installing apps, errors and crashes'),
            ('Account and access', 'key-round', 'Passwords, locked accounts and permissions'),
            ('Network and Wi-Fi', 'wifi', 'Internet, Wi-Fi and slow connections'),
            ('Email', 'mail', 'Outlook, shared mailboxes and calendars'),
            ('Security', 'shield-alert', 'Suspicious emails and lost devices');
        """,
        """
        ALTER TABLE tickets ADD COLUMN merged_into_id INTEGER REFERENCES tickets(id);
        CREATE INDEX ix_tickets_merged ON tickets(merged_into_id);
        ALTER TABLE users ADD COLUMN email_notifications INTEGER NOT NULL DEFAULT 1;
        CREATE TABLE outbox (
            id INTEGER PRIMARY KEY,
            to_address TEXT NOT NULL,
            subject TEXT NOT NULL,
            body TEXT NOT NULL,
            attempts INTEGER NOT NULL DEFAULT 0,
            next_try_at TEXT NOT NULL
        );
        """
    ];

    public static void Upgrade(Db db)
    {
        db.Execute("PRAGMA journal_mode = WAL");
        var version = (int)db.Count("PRAGMA user_version");
        for (var i = version; i < Migrations.Length; i++)
        {
            db.Transaction(() =>
            {
                db.Execute(Migrations[i]);
                db.Execute($"PRAGMA user_version = {i + 1}");
            });
        }
    }
}
