using CasalPlanner.Domain.Entities;
using CasalPlanner.Infrastructure.Persistence;
using CasalPlanner.Infrastructure.Services;
using CasalPlanner.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Moq;
using Xunit;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CasalPlanner.Tests;

public class AuthServiceTests
{
    private readonly Mock<MongoDbContext> _contextMock;
    private readonly Mock<IConfiguration> _configMock;
    private readonly Mock<ILogger<AuthService>> _loggerMock;
    private readonly Mock<IEmailService> _emailServiceMock;
    private readonly AuthService _service;

    public AuthServiceTests()
    {
        var settings = Options.Create(new MongoDBSettings { ConnectionString = "mongodb://localhost", DatabaseName = "TestDB" });
        _contextMock = new Mock<MongoDbContext>(settings);
        _configMock = new Mock<IConfiguration>();
        
        _configMock.Setup(c => c["JWT_SECRET_KEY"]).Returns(new string('a', 32));
        _configMock.Setup(c => c["JWT_ISSUER"]).Returns("issuer");
        _configMock.Setup(c => c["JWT_AUDIENCE"]).Returns("audience");

        _loggerMock = new Mock<ILogger<AuthService>>();
        _emailServiceMock = new Mock<IEmailService>();

        _service = new AuthService(
            _contextMock.Object,
            _configMock.Object
        );
    }

    private Mock<IMongoCollection<T>> SetupMockCollection<T>(List<T> data)
    {
        var mockCollection = new Mock<IMongoCollection<T>>();

        mockCollection.Setup(c => c.FindAsync(
            It.IsAny<FilterDefinition<T>>(),
            It.IsAny<FindOptions<T, T>>(),
            It.IsAny<CancellationToken>()))
            .ReturnsAsync((FilterDefinition<T> filter, FindOptions<T, T> _, CancellationToken _) =>
            {
                IEnumerable<T> filtered = data;
                if (filter is ExpressionFilterDefinition<T> exprFilter)
                {
                    var predicate = exprFilter.Expression.Compile();
                    filtered = data.Where(predicate).ToList();
                }

                var mockCursor = new Mock<IAsyncCursor<T>>();
                mockCursor.Setup(_ => _.Current).Returns(filtered);
                mockCursor.SetupSequence(_ => _.MoveNext(It.IsAny<CancellationToken>()))
                    .Returns(true)
                    .Returns(false);
                mockCursor.SetupSequence(_ => _.MoveNextAsync(It.IsAny<CancellationToken>()))
                    .ReturnsAsync(true)
                    .ReturnsAsync(false);
                return mockCursor.Object;
            });

        return mockCollection;
    }

    private static string Sha256Base64(string token) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    [Fact]
    public async Task GerarERegistrarRefreshToken_Individual_ShouldGenerateTokenAndUpdateUser()
    {
        var mockCollection = new Mock<IMongoCollection<Usuario>>();
        _contextMock.Setup(c => c.Usuarios).Returns(mockCollection.Object);

        var (token, expiraEm) = await _service.GerarERegistrarRefreshToken("user-1");

        Assert.NotNull(token);
        Assert.True(token.Length > 0);
        Assert.InRange(expiraEm, DateTime.UtcNow.AddDays(179).AddHours(23), DateTime.UtcNow.AddDays(180).AddSeconds(5));

        mockCollection.Verify(c => c.UpdateOneAsync(
            It.IsAny<FilterDefinition<Usuario>>(),
            It.IsAny<UpdateDefinition<Usuario>>(),
            It.IsAny<UpdateOptions>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GerarERegistrarRefreshToken_Mobile_ShouldUseLongLifetime()
    {
        var mockCollection = new Mock<IMongoCollection<Usuario>>();
        _contextMock.Setup(c => c.Usuarios).Returns(mockCollection.Object);

        var (_, expiraEm) = await _service.GerarERegistrarRefreshToken("user-1", isMobile: true);

        Assert.InRange(expiraEm, DateTime.UtcNow.AddDays(3649), DateTime.UtcNow.AddDays(3650).AddSeconds(1));
    }

    [Fact]
    public async Task ValidarRefreshToken_ValidHashedToken_ReturnsUser()
    {
        var rawToken = "valid-token";
        var usuario = new Usuario
        {
            Id = "user-1",
            TipoConta = TipoConta.Individual,
            RefreshToken = Sha256Base64(rawToken),
            RefreshTokenExpiraEm = DateTime.UtcNow.AddDays(1)
        };

        var mockCollection = SetupMockCollection(new List<Usuario> { usuario });
        _contextMock.Setup(c => c.Usuarios).Returns(mockCollection.Object);

        var (u, pessoa) = await _service.ValidarRefreshToken(rawToken);

        Assert.NotNull(u);
        Assert.Equal("user-1", u.Id);
        Assert.Null(pessoa);
    }

    [Fact]
    public async Task ValidarRefreshToken_UnhashedOrInvalidToken_ReturnsNull()
    {
        var rawToken = "valid-token";
        var usuario = new Usuario
        {
            Id = "user-1",
            TipoConta = TipoConta.Individual,
            RefreshToken = rawToken, // sem hash -> não deve bater
            RefreshTokenExpiraEm = DateTime.UtcNow.AddDays(1)
        };

        var mockCollection = SetupMockCollection(new List<Usuario> { usuario });
        _contextMock.Setup(c => c.Usuarios).Returns(mockCollection.Object);

        var (u, _) = await _service.ValidarRefreshToken(rawToken);

        Assert.Null(u);
    }

    [Fact]
    public async Task ObterCasalPorCodigo_DifferentSpouseEmailAndCode_ReturnsNull()
    {
        var casal = new Usuario
        {
            Id = "casal-1",
            TipoConta = TipoConta.Casal,
            IsCasal = true,
            CasalInfo = new CasalInfo
            {
                EmailPessoa1 = "p1@teste.com",
                ResetCodePessoa1 = "111111",
                ResetCodeExpiresAtPessoa1 = DateTime.UtcNow.AddMinutes(10),
                EmailPessoa2 = "p2@teste.com",
                ResetCodePessoa2 = "222222",
                ResetCodeExpiresAtPessoa2 = DateTime.UtcNow.AddMinutes(10)
            }
        };

        var mockCollection = SetupMockCollection(new List<Usuario> { casal });
        _contextMock.Setup(c => c.Usuarios).Returns(mockCollection.Object);

        var mismatched = await _service.ObterCasalPorCodigo("p1@teste.com", "222222");
        var matched = await _service.ObterCasalPorCodigo("p2@teste.com", "222222");

        Assert.Null(mismatched);
        Assert.NotNull(matched);
        Assert.Equal("casal-1", matched.Id);
    }
}
