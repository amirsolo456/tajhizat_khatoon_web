using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
namespace Store.Migrations;

[DbContext(typeof(Store.Data.KhatoonDbContext))]
[Migration("202603240001_AddAdminIdentity")]
public partial class AddAdminIdentity : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.Sql(@"
CREATE TABLE AdminRoles (Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AdminRoles PRIMARY KEY, Name nvarchar(256) NULL, NormalizedName nvarchar(256) NULL, ConcurrencyStamp nvarchar(max) NULL);
CREATE UNIQUE INDEX RoleNameIndex ON AdminRoles(NormalizedName) WHERE NormalizedName IS NOT NULL;
CREATE TABLE AdminUsers (Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AdminUsers PRIMARY KEY, UserName nvarchar(256) NULL, NormalizedUserName nvarchar(256) NULL, Email nvarchar(256) NULL, NormalizedEmail nvarchar(256) NULL, EmailConfirmed bit NOT NULL, PasswordHash nvarchar(max) NULL, SecurityStamp nvarchar(max) NULL, ConcurrencyStamp nvarchar(max) NULL, PhoneNumber nvarchar(max) NULL, PhoneNumberConfirmed bit NOT NULL, TwoFactorEnabled bit NOT NULL, LockoutEnd datetimeoffset NULL, LockoutEnabled bit NOT NULL, AccessFailedCount int NOT NULL, CreatedUtc datetime2 NOT NULL, LastLoginUtc datetime2 NULL);
CREATE UNIQUE INDEX UserNameIndex ON AdminUsers(NormalizedUserName) WHERE NormalizedUserName IS NOT NULL;
CREATE INDEX EmailIndex ON AdminUsers(NormalizedEmail);
CREATE TABLE AdminUserRoles (UserId bigint NOT NULL, RoleId bigint NOT NULL, CONSTRAINT PK_AdminUserRoles PRIMARY KEY (UserId, RoleId), CONSTRAINT FK_AdminUserRoles_Users FOREIGN KEY (UserId) REFERENCES AdminUsers(Id) ON DELETE CASCADE, CONSTRAINT FK_AdminUserRoles_Roles FOREIGN KEY (RoleId) REFERENCES AdminRoles(Id) ON DELETE CASCADE);
CREATE TABLE AdminUserClaims (Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AdminUserClaims PRIMARY KEY, UserId bigint NOT NULL, ClaimType nvarchar(max) NULL, ClaimValue nvarchar(max) NULL, CONSTRAINT FK_AdminUserClaims_Users FOREIGN KEY (UserId) REFERENCES AdminUsers(Id) ON DELETE CASCADE);
CREATE TABLE AdminRoleClaims (Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AdminRoleClaims PRIMARY KEY, RoleId bigint NOT NULL, ClaimType nvarchar(max) NULL, ClaimValue nvarchar(max) NULL, CONSTRAINT FK_AdminRoleClaims_Roles FOREIGN KEY (RoleId) REFERENCES AdminRoles(Id) ON DELETE CASCADE);
CREATE TABLE AdminUserLogins (LoginProvider nvarchar(128) NOT NULL, ProviderKey nvarchar(128) NOT NULL, ProviderDisplayName nvarchar(max) NULL, UserId bigint NOT NULL, CONSTRAINT PK_AdminUserLogins PRIMARY KEY (LoginProvider, ProviderKey), CONSTRAINT FK_AdminUserLogins_Users FOREIGN KEY (UserId) REFERENCES AdminUsers(Id) ON DELETE CASCADE);
CREATE TABLE AdminUserTokens (UserId bigint NOT NULL, LoginProvider nvarchar(128) NOT NULL, Name nvarchar(128) NOT NULL, Value nvarchar(max) NULL, CONSTRAINT PK_AdminUserTokens PRIMARY KEY (UserId, LoginProvider, Name), CONSTRAINT FK_AdminUserTokens_Users FOREIGN KEY (UserId) REFERENCES AdminUsers(Id) ON DELETE CASCADE);");
    }
    protected override void Down(MigrationBuilder m) => m.Sql("DROP TABLE AdminUserTokens; DROP TABLE AdminUserLogins; DROP TABLE AdminRoleClaims; DROP TABLE AdminUserClaims; DROP TABLE AdminUserRoles; DROP TABLE AdminUsers; DROP TABLE AdminRoles;");
}
