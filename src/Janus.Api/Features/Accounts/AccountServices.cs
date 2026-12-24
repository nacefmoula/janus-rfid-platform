using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;

namespace Janus.Api.Features.Accounts;

/// <summary>Services des routes de connexion, liés en une fois par <c>[AsParameters]</c>.</summary>
internal readonly record struct AccountServices(
    JanusDbContext Db, IConfiguration Configuration, PasswordVerifier Passwords, SecondFactorProtector Protector, StrangerThrottle Strangers, TimeProvider TimeProvider);
