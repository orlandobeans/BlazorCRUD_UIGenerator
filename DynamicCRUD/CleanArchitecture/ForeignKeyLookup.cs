namespace DynamicCRUD.CleanArchitecture;

/// <summary>
/// A foreign key whose table is generated in the solution, so the UI shows a dropdown of that table's records (from its
/// lookup endpoint) instead of a number, and their names in lists.
/// </summary>
/// <param name="Property">The foreign-key property, e.g. AccountId.</param>
/// <param name="EntityName">The entity it refers to, e.g. Account.</param>
/// <param name="Resource">That entity's API route, e.g. api/accounts.</param>
/// <param name="Label">Caption for the dropdown and list column, e.g. "Account".</param>
/// <param name="DefaultsToCurrentUser">An owner column pointing at the user table: a new record starts with the signed-in user.</param>
public sealed record ForeignKeyLookup(
    PropertyDefinition Property, string EntityName, string Resource, string Label, bool DefaultsToCurrentUser = false)
{
    /// <summary>Key type without nullability, e.g. "int".</summary>
    public string KeyType => Property.ClrType;

    /// <summary>Field holding the chosen record in the dialog, e.g. _accountId.</summary>
    public string Field => "_" + char.ToLowerInvariant(Property.Name[0]) + Property.Name[1..];

    /// <summary>Field holding id → name for the current list page, e.g. _accountIdNames.</summary>
    public string NamesField => Field + "Names";
}

/// <summary>
/// The generated table that lists the application's users, found by its link to the sign-in accounts
/// (e.g. dbo.User.IdentityId = AspNetUsers.Id). Lets other tables default owners to, and record changes by, the
/// signed-in user's record.
/// </summary>
public sealed record UserTable(string EntityName, string PluralName, string KeyName, string KeyType, string LinkProperty)
{
    public string Resource => $"api/{PluralName.ToLowerInvariant()}";

    public static UserTable? From(EntityDefinition e) => e.IdentityLinkProperty is { } link
        ? new UserTable(e.Name, e.PluralName, e.Key.Name, e.Key.ClrType, link.Name)
        : null;

    /// <summary>C# that looks up the signed-in user's record key (null when they have none), for a command handler.</summary>
    public string RecordIdQuery =>
        $"var userRecordId = currentUser.UserId is {{ }} identityId\n" +
        $"    ? await context.Set<{EntityName}>().Where(u => u.{LinkProperty} == identityId).Select(u => ({KeyType}?)u.{KeyName}).FirstOrDefaultAsync(cancellationToken)\n" +
        $"    : null;";
}

/// <summary>
/// A foreign key of several columns whose table (with a composite key) is generated: that table's records link to this
/// table's matching records (a related list).
/// </summary>
/// <param name="EntityName">The entity it refers to, e.g. OrderLine.</param>
/// <param name="Label">Shown after the list's title when one table refers to the same entity more than once.</param>
/// <param name="Properties">Its columns, in the order of the referenced entity's key.</param>
public sealed record CompositeRelation(string EntityName, string Label, IReadOnlyList<PropertyDefinition> Properties);
