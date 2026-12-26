namespace Patchbay.Services;

public sealed class ArticleService(Db db, TimeProvider clock)
{
    private const string Select = """
        SELECT a.*, c.name AS category_name, c.icon AS category_icon, u.name AS author_name,
            (SELECT COUNT(*) FROM article_votes v WHERE v.article_id = a.id AND v.helpful = 1) AS helpful,
            (SELECT COUNT(*) FROM article_votes v WHERE v.article_id = a.id AND v.helpful = 0) AS not_helpful
        FROM articles a JOIN categories c ON c.id = a.category_id JOIN users u ON u.id = a.author_id
        """;

    private static readonly HashSet<string> Filler = new(StringComparer.OrdinalIgnoreCase)
        { "the", "and", "not", "for", "with", "can", "cant", "can't", "my", "won't", "wont", "is", "to", "it", "on", "in", "how", "from", "has", "have", "are" };

    private static bool SeesAll(User u) => u.Role is Role.Agent or Role.Admin;

    public Article? Find(long id, User viewer) =>
        db.First<Article>(Select + " WHERE a.id = @id AND (@all = 1 OR a.audience = 'Everyone')", new { id, all = SeesAll(viewer) });

    public List<Article> Search(string? q, long? category, User viewer, int limit = 100)
    {
        // Rank by how many of the typed words appear, with title matches worth more.
        var words = (q ?? "").Split([' ', ',', '.', '?', '!'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 1 && !Filler.Contains(w)).Take(8).ToList();
        var all = db.Query<Article>(Select + " WHERE (@all = 1 OR a.audience = 'Everyone') AND (@category IS NULL OR a.category_id = @category) ORDER BY a.views DESC",
            new { all = SeesAll(viewer), category });
        if (string.IsNullOrWhiteSpace(q)) return all.Take(limit).ToList();
        return all.Select(a => (Article: a, Score: words.Sum(w =>
                (a.Title.Contains(w, StringComparison.OrdinalIgnoreCase) ? 4 : 0) +
                (a.Summary.Contains(w, StringComparison.OrdinalIgnoreCase) ? 2 : 0) +
                (a.Body.Contains(w, StringComparison.OrdinalIgnoreCase) ? 1 : 0))))
            .Where(x => x.Score > 1).OrderByDescending(x => x.Score).Take(limit).Select(x => x.Article).ToList();
    }

    public void CountView(long id) => db.Execute("UPDATE articles SET views = views + 1 WHERE id = @id", new { id });

    public void Vote(long articleId, bool helpful, User user)
    {
        if (Find(articleId, user) is null) throw new RuleException("That article doesn't exist.");
        db.Execute("INSERT INTO article_votes VALUES (@articleId, @user, @helpful) ON CONFLICT(article_id, user_id) DO UPDATE SET helpful = @helpful",
            new { articleId, user = user.Id, helpful });
    }

    public long Save(Article a, long by)
    {
        if (string.IsNullOrWhiteSpace(a.Title) || string.IsNullOrWhiteSpace(a.Summary) || string.IsNullOrWhiteSpace(a.Body))
            throw new RuleException("An article needs a title, a one-line summary and some content.");
        if (db.Count("SELECT COUNT(*) FROM categories WHERE id = @CategoryId", a) == 0) throw new RuleException("Choose a category.");
        a.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        a.AuthorId = by;
        if (a.Id == 0)
            return db.Insert("""
                INSERT INTO articles (title, summary, body, category_id, audience, author_id, updated_at)
                VALUES (@Title, @Summary, @Body, @CategoryId, @Audience, @AuthorId, @UpdatedAt)
                """, a);
        db.Execute("UPDATE articles SET title = @Title, summary = @Summary, body = @Body, category_id = @CategoryId, audience = @Audience, updated_at = @UpdatedAt WHERE id = @Id", a);
        return a.Id;
    }

    public void Delete(long id) => db.Execute("DELETE FROM articles WHERE id = @id", new { id });
}
