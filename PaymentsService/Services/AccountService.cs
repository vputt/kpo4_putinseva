using Microsoft.EntityFrameworkCore;
using PaymentsService.Data;
using PaymentsService.Models;

namespace PaymentsService.Services;

public class AccountService
{
    private readonly PaymentsDbContext _context;

    public AccountService(PaymentsDbContext context)
    {
        _context = context;
    }

    public async Task<Account?> GetAccountByUserIdAsync(Guid userId)
    {
        return await _context.Accounts
            .Include(a => a.Transactions)
            .FirstOrDefaultAsync(a => a.UserId == userId);
    }

    public async Task<Account> CreateAccountAsync(Guid userId)
    {
        var existingAccount = await GetAccountByUserIdAsync(userId);
        if (existingAccount != null)
        {
            throw new InvalidOperationException("Account already exists for this user");
        }

        var account = new Account
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Balance = 0,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _context.Accounts.Add(account);
        await _context.SaveChangesAsync();
        return account;
    }

    public async Task<Account> ReplenishAccountAsync(Guid userId, decimal amount)
    {
        var account = await GetAccountByUserIdAsync(userId);
        if (account == null)
        {
            throw new InvalidOperationException("Account not found");
        }

        if (amount <= 0)
        {
            throw new ArgumentException("Amount must be positive");
        }

        account.Balance += amount;
        account.UpdatedAt = DateTime.UtcNow;

        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            OrderId = Guid.Empty,
            Amount = amount,
            Type = TransactionType.Deposit,
            CreatedAt = DateTime.UtcNow
        };

        _context.Transactions.Add(transaction);
        await _context.SaveChangesAsync();
        return account;
    }

    public async Task<(bool Success, string? FailReason)> ProcessPaymentAsync(Guid userId, Guid orderId, decimal amount)
    {
        // Проверяем идемпотентность
        var existingTransaction = await _context.Transactions
            .FirstOrDefaultAsync(t => t.OrderId == orderId && t.Type == TransactionType.Withdrawal);
        
        if (existingTransaction != null)
        {
            return (true, null); // Уже обработано
        }

        var account = await _context.Accounts
            .Where(a => a.UserId == userId)
            .FirstOrDefaultAsync();
        
        if (account == null)
        {
            return (false, "Account not found"); // Нет счета
        }

        if (account.Balance < amount)
        {
            return (false, "Insufficient funds"); // Недостаточно денег
        }

        // Списание денег
        account.Balance -= amount;
        account.UpdatedAt = DateTime.UtcNow;

        var paymentTransaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            OrderId = orderId,
            Amount = amount,
            Type = TransactionType.Withdrawal,
            CreatedAt = DateTime.UtcNow
        };

        _context.Transactions.Add(paymentTransaction);
        // SaveChanges будет вызван в вызывающем коде в рамках транзакции
        
        return (true, null);
    }
}

