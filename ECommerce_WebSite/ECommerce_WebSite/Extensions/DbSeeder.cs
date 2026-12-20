using Entities.Models;
using Microsoft.AspNetCore.Identity;

namespace ECommerce_WebSite.Extensions
{
    public class DbSeeder
    {
        public static async Task SeedRolesAndAdminAsync(IServiceProvider serviceProvider)
        {
            // 1. Resolve RoleManager and UserManager from the DI Container
            var roleManager = serviceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            var userManager = serviceProvider.GetRequiredService<UserManager<App_User>>();
            var configuration = serviceProvider.GetRequiredService<IConfiguration>();

            // 2. Define the system roles
            string[] roleNames = { "Admin", "Customer" };

            // 3. Loop through and create them if they don't exist
            foreach (var roleName in roleNames)
            {
                var roleExist = await roleManager.RoleExistsAsync(roleName);
                if (!roleExist)
                {
                    await roleManager.CreateAsync(new IdentityRole(roleName));
                }
            }

            var environment = serviceProvider.GetRequiredService<IHostEnvironment>();
            var userId = configuration["DevelopmentAdmin:UserId"];
            if (environment.IsDevelopment() && !string.IsNullOrWhiteSpace(userId))
            {
                var user = await userManager.FindByIdAsync(userId);
                if (user != null && !await userManager.IsInRoleAsync(user, "Admin"))
                    await userManager.AddToRoleAsync(user, "Admin");
            }
        }
    }
}
