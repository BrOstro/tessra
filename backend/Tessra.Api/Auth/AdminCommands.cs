using Microsoft.AspNetCore.Identity;
using Tessra.Api.Data;
using Tessra.Api.Security;

namespace Tessra.Api.Auth;

/// <summary>Local maintenance commands, run as <c>dotnet Tessra.Api.dll admin ...</c> on the host or in the container.</summary>
public static class AdminCommands
{
    public static bool IsAdminCommand(string[] args) => args is ["admin", ..];

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, TextWriter output)
    {
        if (args is not ["admin", "reset-password", var userName])
        {
            await output.WriteLineAsync("Usage: admin reset-password <user name>");
            return 2;
        }

        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await users.FindByNameAsync(userName);
        if (user is null)
        {
            await output.WriteLineAsync($"No user named '{userName}'.");
            return 1;
        }

        var password = SecretTokens.Generate()[..24];
        await users.RemovePasswordAsync(user);
        var result = await users.AddPasswordAsync(user, password);
        if (!result.Succeeded)
        {
            await output.WriteLineAsync(string.Join(" ", result.Errors.Select(e => e.Description)));
            return 1;
        }
        await users.SetLockoutEndDateAsync(user, null);
        await users.ResetAccessFailedCountAsync(user);
        await output.WriteLineAsync($"Password for '{user.UserName}' reset. Other sessions are signed out. New password: {password}");
        return 0;
    }
}
