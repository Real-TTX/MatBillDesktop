using System.Text.RegularExpressions;
using MatBill.Domain.Billing;
using MatBill.Core.Models;

namespace MatBill.Core.Business;

/// <summary>The customers of the open library: list, save (a new one gets the next customer number), archive, delete.</summary>
public static partial class CustomerService
{
    public static IReadOnlyList<Customer> List(bool withArchived = true) =>
        Session is { } session ? [.. session.Index.All<Customer>().Where(customer => withArchived || !customer.IsArchived).OrderBy(customer => customer.Name, StringComparer.CurrentCultureIgnoreCase)] : [];

    public static Customer? Find(Guid id) => Session?.Index.Find<Customer>(id);

    /// <summary>The documents of a customer (newest first).</summary>
    public static IReadOnlyList<BillDocument> DocumentsOf(Guid id) =>
        Session is { } session ? [.. session.Index.All<BillDocument>().Where(document => document.CustomerId == id).OrderByDescending(document => document.Date)] : [];

    /// <summary>
    /// Saves a customer – a new one (revision 0) or the change of the revision it was loaded with. A new customer without a number gets the next one of the
    /// customer range of the company (a folder library gives it for good; MatBill gives it itself).
    /// </summary>
    public static async Task<Customer> SaveAsync(Customer customer)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        var name = customer.Name.Trim();
        if (name.Length == 0)
        {
            throw new BusinessException(T("Gib den Namen der Firma oder der Person an.", "Enter the name of the company or person."), nameof(Customer.Name));
        }

        if (name.Length > 200)
        {
            throw new BusinessException(T("Der Name ist zu lang (höchstens 200 Zeichen).", "The name is too long (at most 200 characters)."), nameof(Customer.Name));
        }

        var email = customer.Email.Trim();
        if (email.Length > 0 && !EmailRegex().IsMatch(email))
        {
            throw new BusinessException(T("Diese E-Mail-Adresse sieht nicht richtig aus.", "This email address doesn’t look right."), nameof(Customer.Email));
        }

        if (customer.PaymentTermDays is < 0 or > 365)
        {
            throw new BusinessException(T("Das Zahlungsziel liegt zwischen 0 und 365 Tagen.", "Payment terms are between 0 and 365 days."), nameof(Customer.PaymentTermDays));
        }

        var number = customer.Number.Trim();
        if (number.Length > 0 && session.Index.All<Customer>().Any(other => other.Id != customer.Id && other.Number.Equals(number, StringComparison.OrdinalIgnoreCase)))
        {
            throw new BusinessException(F("Die Kundennummer {0} hat schon ein anderer Kunde.", "Another customer already has the customer number {0}.", number), nameof(Customer.Number));
        }

        return await session.ChangeOneByOneAsync(async () =>
        {
            if (number.Length == 0 && customer.Revision == 0 && !session.Source.IsServer)
            {
                var pattern = session.Index.Company.CustomerNumberPattern;
                number = NumberPattern.Problem(pattern) is null ? await session.Source.NextCustomerNumberAsync(pattern, customer.Id, session.Stopping) : "";
            }

            var cleaned = customer with
            {
                Name = name,
                Number = number,
                Email = email,
                ContactName = customer.ContactName.Trim(),
                Phone = customer.Phone.Trim(),
                Street = customer.Street.Trim(),
                PostalCode = customer.PostalCode.Trim(),
                City = customer.City.Trim(),
                Country = customer.Country.Trim().Length == 0 ? "Deutschland" : customer.Country.Trim(),
                VatId = customer.VatId.Trim(),
                BuyerReference = customer.BuyerReference.Trim(),
                Note = customer.Note.Trim(),
            };
            var saved = await session.Source.SaveAsync(session.Index, cleaned, customer.Revision, customer.Revision == 0 ? "Angelegt" : "Geändert", session.Stopping);
            LibraryService.RaiseChanged();
            return saved;
        });
    }

    /// <summary>Deletes a customer; one that a draft or a series still uses is refused (archive it instead). Issued documents keep their copy of the address.</summary>
    public static async Task DeleteAsync(Guid id)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        AccessPolicy.EnsureDeleteAllowed();
        var customer = Find(id) ?? throw new BusinessException(T("Diesen Kunden gibt es nicht mehr.", "This customer no longer exists."));
        if (session.Index.All<BillDocument>().Any(document => document.CustomerId == id && document.IsDraft))
        {
            throw new BusinessException(F("„{0}“ hat noch Entwürfe. Stelle sie aus oder lösche sie – oder archiviere den Kunden.", "“{0}” still has drafts. Issue or delete them – or archive the customer.", customer.Name));
        }

        if (session.Index.All<RecurringInvoice>().Any(series => series.CustomerId == id && series.Status != RecurringStatus.Ended))
        {
            throw new BusinessException(F("„{0}“ hat eine laufende Serie. Beende sie – oder archiviere den Kunden.", "“{0}” has an active recurring invoice. End it – or archive the customer.", customer.Name));
        }

        await session.ChangeOneByOneAsync(async () =>
        {
            await session.Source.DeleteAsync(session.Index, customer, session.Stopping);
            return true;
        });
        LibraryService.RaiseChanged();
    }

    private static LibrarySession? Session => LibraryService.Session;

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRegex();
}

/// <summary>The products and services of the open library.</summary>
public static class ProductService
{
    public static IReadOnlyList<Product> List(bool onlyActive = false) =>
        LibraryService.Session is { } session ? [.. session.Index.All<Product>().Where(product => !onlyActive || product.IsActive).OrderBy(product => product.Name, StringComparer.CurrentCultureIgnoreCase)] : [];

    public static Product? Find(Guid id) => LibraryService.Session?.Index.Find<Product>(id);

    public static async Task<Product> SaveAsync(Product product)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        var name = product.Name.Trim();
        if (name.Length == 0)
        {
            throw new BusinessException(T("Gib dem Artikel einen Namen.", "Give the product a name."), nameof(Product.Name));
        }

        if (product.TaxRate is < 0 or > 100)
        {
            throw new BusinessException(T("Der Steuersatz liegt zwischen 0 und 100 %.", "The tax rate is between 0 and 100%."), nameof(Product.TaxRate));
        }

        var saved = await session.ChangeOneByOneAsync(() => session.Source.SaveAsync(session.Index, product with
        {
            Name = name,
            Number = product.Number.Trim(),
            Description = product.Description.Trim(),
            Unit = product.Unit.Trim(),
            UnitPrice = Math.Round(product.UnitPrice, 4),
        }, product.Revision, product.Revision == 0 ? "Angelegt" : "Geändert", session.Stopping));
        LibraryService.RaiseChanged();
        return saved;
    }

    public static async Task DeleteAsync(Guid id)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        AccessPolicy.EnsureDeleteAllowed();
        var product = Find(id) ?? throw new BusinessException(T("Diesen Artikel gibt es nicht mehr.", "This product no longer exists."));
        await session.ChangeOneByOneAsync(async () =>
        {
            await session.Source.DeleteAsync(session.Index, product, session.Stopping);
            return true;
        });
        LibraryService.RaiseChanged();
    }

    /// <summary>A position from a product (a copy: a later price change never changes the document).</summary>
    public static DocumentLine LineOf(Product product, bool taxExempt) => new()
    {
        ProductId = product.Id,
        Name = product.Name,
        Description = product.Description,
        Quantity = 1m,
        Unit = product.Unit,
        UnitPrice = product.UnitPrice,
        TaxRate = taxExempt ? 0m : product.TaxRate,
    };
}
