namespace TaskbarFolders.Manager.Services;

/// <summary>Programs Windows starts when the current user signs in.</summary>
public interface IRunKey
{
    /// <summary>Adds or replaces an entry.</summary>
    /// <param name="name">Name of the entry.</param>
    /// <param name="command">Complete command line.</param>
    void Set(string name, string command);

    /// <summary>Removes an entry if it exists.</summary>
    /// <param name="name">Name of the entry.</param>
    void Delete(string name);
}
