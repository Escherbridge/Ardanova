namespace ArdaNova.Infrastructure.UnitOfWork;

using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

public class UnitOfWork : IUnitOfWork
{
    private readonly ArdaNovaDbContext _context;
    private readonly List<Action> _afterCommitCallbacks = [];
    private IDbContextTransaction? _transaction;

    public UnitOfWork(ArdaNovaDbContext context)
    {
        _context = context;
    }

    public void RunAfterCommit(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        _afterCommitCallbacks.Add(callback);
    }

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var written = await _context.SaveChangesAsync(cancellationToken);
            if (_transaction is null)
                FlushAfterCommitCallbacks();
            return written;
        }
        catch
        {
            if (_transaction is null)
                _afterCommitCallbacks.Clear();
            throw;
        }
    }

    public async Task BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        _transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
    }

    public async Task CommitTransactionAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (_transaction is not null)
            {
                await _transaction.CommitAsync(cancellationToken);
                await _transaction.DisposeAsync();
                _transaction = null;
            }
            FlushAfterCommitCallbacks();
        }
        catch
        {
            _afterCommitCallbacks.Clear();
            throw;
        }
    }

    public async Task RollbackTransactionAsync(CancellationToken cancellationToken = default)
    {
        _afterCommitCallbacks.Clear();
        if (_transaction is not null)
        {
            await _transaction.RollbackAsync(cancellationToken);
            await _transaction.DisposeAsync();
            _transaction = null;
        }
    }

    public void ClearTrackedChanges()
    {
        _afterCommitCallbacks.Clear();
        _context.ChangeTracker.Clear();
    }

    private void FlushAfterCommitCallbacks()
    {
        if (_afterCommitCallbacks.Count == 0)
            return;

        var pending = _afterCommitCallbacks.ToArray();
        _afterCommitCallbacks.Clear();
        foreach (var callback in pending)
        {
            try
            {
                callback();
            }
            catch
            {
                // Post-commit best-effort hooks must never fail already committed writes.
            }
        }
    }

    public void MarkPersisted(object entity, params string[] writtenProperties)
    {
        if (writtenProperties.Length == 0)
            throw new ArgumentException("Name the columns the compare-and-set wrote; a whole-row accept would drop other pending changes.", nameof(writtenProperties));

        var entry = _context.Entry(entity);
        if (entry.State is not (EntityState.Modified or EntityState.Unchanged))
            return;

        // Only the CAS's own columns: Property() throws for a name the row does not have.
        foreach (var name in writtenProperties)
        {
            var property = entry.Property(name);
            property.OriginalValue = property.CurrentValue;
            property.IsModified = false;
        }
    }

    public void Dispose()
    {
        _transaction?.Dispose();
        _context.Dispose();
    }
}
