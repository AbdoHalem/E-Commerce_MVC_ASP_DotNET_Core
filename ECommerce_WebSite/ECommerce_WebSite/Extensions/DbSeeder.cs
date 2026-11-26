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

            // Read Admin Email securely from Configuration (User Secrets / Env Vars)
            string? adminEmail = configuration["AdminSettings:Email"];

            if (!string.IsNullOrWhiteSpace(adminEmail))
            {
                var adminUser = await userManager.FindByEmailAsync(adminEmail);
                // Check if the user already has the Admin role
                if (adminUser != null && !await userManager.IsInRoleAsync(adminUser, "Admin"))
                {
                    // Assign the Admin role
                    await userManager.AddToRoleAsync(adminUser, "Admin");
                }
            }
        }
    }
}
