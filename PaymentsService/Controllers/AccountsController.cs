using Microsoft.AspNetCore.Mvc;
using PaymentsService.DTOs;
using PaymentsService.Services;

namespace PaymentsService.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AccountsController : ControllerBase
{
    private readonly AccountService _accountService;
    private readonly ILogger<AccountsController> _logger;

    public AccountsController(AccountService accountService, ILogger<AccountsController> logger)
    {
        _accountService = accountService;
        _logger = logger;
    }

    [HttpPost]
    public async Task<IActionResult> CreateAccount([FromBody] CreateAccountRequest request)
    {
        try
        {
            var account = await _accountService.CreateAccountAsync(request.UserId);
            return Ok(new
            {
                Id = account.Id,
                UserId = account.UserId,
                Balance = account.Balance,
                CreatedAt = account.CreatedAt
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { Error = ex.Message });
        }
    }

    [HttpPost("{userId}/replenish")]
    public async Task<IActionResult> ReplenishAccount(Guid userId, [FromBody] ReplenishAccountRequest request)
    {
        try
        {
            var account = await _accountService.ReplenishAccountAsync(userId, request.Amount);
            return Ok(new
            {
                Id = account.Id,
                UserId = account.UserId,
                Balance = account.Balance,
                UpdatedAt = account.UpdatedAt
            });
        }
        catch (InvalidOperationException ex)
        {
            return NotFound(new { Error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { Error = ex.Message });
        }
    }

    [HttpGet("{userId}/balance")]
    public async Task<IActionResult> GetBalance(Guid userId)
    {
        var account = await _accountService.GetAccountByUserIdAsync(userId);
        if (account == null)
        {
            return NotFound(new { Error = "Account not found" });
        }

        return Ok(new
        {
            UserId = account.UserId,
            Balance = account.Balance
        });
    }
}

