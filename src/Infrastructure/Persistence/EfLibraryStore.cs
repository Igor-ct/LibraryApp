using Core.Abstractions;
using Core.Domain;
using Core.Exceptions;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure;

public sealed class EfLibraryStore(AppDbContext db) : ILibraryStore
{
    private static BookCopy ToDomain(CopyRow row) =>
        BookCopy.Create(row.Id, row.Book.Isbn, row.Book.Title, row.Book.Year, row.Book.Author, row.IsIssued);

    private static BookRow ToBookRow(BookCopy c) =>
        new() { Isbn = c.Isbn, Title = c.Title, Author = c.Author, Year = c.Year };

    private static bool SameEdition(BookRow b, BookCopy c) =>
        b.Title == c.Title && b.Author == c.Author && b.Year == c.Year;

    private static DomainException EditionConflict(BookRow b)
    {
        var authorPart = string.IsNullOrWhiteSpace(b.Author) ? "" : $", автор: {b.Author}";
        return new($"Видання з ISBN {b.Isbn} уже існує («{b.Title}»{authorPart}, {b.Year}). Змінювати дані існуючого видання через примірник не можна.");
    }

    private IQueryable<CopyRow> ReadQuery => db.Copies.AsNoTracking().Include(c => c.Book);

    public IReadOnlyList<BookCopy> List() =>
        ReadQuery.OrderBy(c => c.Id).AsEnumerable().Select(ToDomain).ToList();

    public BookCopy? GetById(string id) =>
        ReadQuery.SingleOrDefault(c => c.Id == id) is { } row ? ToDomain(row) : null;

    public void Add(BookCopy item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (db.Copies.Any(c => c.Id == item.Id))
            throw new DomainException($"Примірник з id={item.Id} уже існує.");

        var book = db.Books.SingleOrDefault(b => b.Isbn == item.Isbn);
        if (book is null)
        {
            book = ToBookRow(item);
            db.Books.Add(book);
        }
        else if (!SameEdition(book, item))
        {
            throw EditionConflict(book);
        }

        db.Copies.Add(new CopyRow { Id = item.Id, Book = book, IsIssued = item.IsIssued });
        Save();
    }

    public void Update(BookCopy item)
    {
        ArgumentNullException.ThrowIfNull(item);

        var row = db.Copies.Include(c => c.Book).SingleOrDefault(c => c.Id == item.Id)
                  ?? throw new DomainException($"Немає примірника з id={item.Id}.");

        using var tx = db.Database.BeginTransaction();

        if (row.Book.Isbn == item.Isbn)
        {
            if (!SameEdition(row.Book, item))
                throw EditionConflict(row.Book);
        }
        else
        {
            var target = db.Books.SingleOrDefault(b => b.Isbn == item.Isbn);
            if (target is null)
            {
                target = ToBookRow(item);
                db.Books.Add(target);
            }
            else if (!SameEdition(target, item))
            {
                throw EditionConflict(target);
            }
            row.Book = target;
        }

        row.IsIssued = item.IsIssued;
        Save();
        PruneEmptyBooks();
        tx.Commit();
    }

    public bool Remove(string id)
    {
        var row = db.Copies.SingleOrDefault(c => c.Id == id);
        if (row is null) return false;

        using var tx = db.Database.BeginTransaction();
        db.Copies.Remove(row);
        Save();
        PruneEmptyBooks();
        tx.Commit();
        return true;
    }

    public IReadOnlyList<BookCopy> Find(Func<BookCopy, bool> predicate) =>
        List().Where(predicate).ToList();

    private void PruneEmptyBooks() =>
        db.Books.Where(b => !b.Copies.Any()).ExecuteDelete();   

    private void Save()
    {
        try { db.SaveChanges(); }
        catch (DbUpdateException ex)
        {
            throw new DomainException("Не вдалося зберегти зміни: порушено обмеження цілісності даних.", ex);
        }
    }
    public bool RemoveByIsbn(string isbn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(isbn);
        var key = isbn.Trim().ToUpperInvariant();

        var book = db.Books.Find(key);
        if (book is null) return false;

        if (db.Copies.Any(c => c.BookIsbn == key && c.IsIssued))
            throw new DomainException($"Неможливо видалити видання {key}: є видані примірники.");

        db.Books.Remove(book);
        Save();
        return true;
    }

    public bool UpdateEdition(string isbn, string title, string? author, int year)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(isbn);
        var key = isbn.Trim().ToUpperInvariant();

        var book = db.Books.Find(key);
        if (book is null) return false;

        book.Title = title.Trim();
        book.Author = string.IsNullOrWhiteSpace(author) ? null : author.Trim();
        book.Year = year;
        Save();
        return true;
    }
}
