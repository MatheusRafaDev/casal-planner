using Microsoft.AspNetCore.Mvc;
using CasalPlanner.Domain.Entities;
using CasalPlanner.Application.DTOs;
using CasalPlanner.Application.Helpers;
using CasalPlanner.Application.Interfaces;
using CasalPlanner.Infrastructure.Services;
using CasalPlanner.Infrastructure.Persistence;
using CasalPlanner.API.Helpers;
using MongoDB.Driver;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;
using CasalPlanner.Domain.Exceptions;
namespace CasalPlanner.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class UsuarioController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly ILogger<UsuarioController> _logger;
    private readonly MongoDbContext _context;
    private readonly IEmailService _emailService;
    private readonly IWebHostEnvironment _environment;
    private readonly CasalPlanner.Application.Interfaces.ICacheService _cacheService;
    private readonly CloudinaryService _cloudinaryService;

    public UsuarioController(
        IAuthService authService,
        ILogger<UsuarioController> logger,
        MongoDbContext context,
        IWebHostEnvironment environment,
        IEmailService emailService,
        CasalPlanner.Application.Interfaces.ICacheService cacheService,
        CloudinaryService cloudinaryService)
    {
        _authService = authService;
        _logger = logger;
        _context = context;
        _environment = environment;
        _emailService = emailService;
        _cacheService = cacheService;
        _cloudinaryService = cloudinaryService;
    }

    private void ClearAuthCookies()
    {
        var sameSite = _environment.IsDevelopment() ? SameSiteMode.Lax : SameSiteMode.None;
        var secure = !_environment.IsDevelopment();
        Response.Cookies.Delete("cp_token", new CookieOptions { HttpOnly = true, Secure = secure, SameSite = sameSite, Path = "/" });
        Response.Cookies.Delete("cp_has_session", new CookieOptions { HttpOnly = false, Secure = secure, SameSite = sameSite, Path = "/" });
        Response.Cookies.Delete("cp_refresh_token", new CookieOptions { HttpOnly = true, Secure = secure, SameSite = sameSite, Path = "/api/auth" });
    }

    private void SetAuthCookies(string token, string refreshToken, bool isMobile)
    {
        var sameSite = _environment.IsDevelopment() ? SameSiteMode.Lax : SameSiteMode.None;
        var secure = !_environment.IsDevelopment();
        var lifetime = SessionLifetimePolicy.GetLifetime(isMobile);
        var expires = DateTime.UtcNow.Add(lifetime);
        Response.Cookies.Append("cp_token", token, new CookieOptions { HttpOnly = true, Secure = secure, SameSite = sameSite, Path = "/", Expires = expires });
        Response.Cookies.Append("cp_has_session", "1", new CookieOptions { HttpOnly = false, Secure = secure, SameSite = sameSite, Path = "/", Expires = expires });
        Response.Cookies.Append("cp_refresh_token", refreshToken, new CookieOptions { HttpOnly = true, Secure = secure, SameSite = sameSite, Path = "/api/auth", Expires = expires });
    }

    private string GetUsuarioId()
    {
        return User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("sub")?.Value
            ?? string.Empty;
    }

    // Lê o e-mail do usuário autenticado a partir do próprio token JWT,
    // em vez de confiar em qualquer valor enviado pelo cliente no corpo da requisição.
    private string GetUsuarioEmailAutenticado()
    {
        return User.FindFirst(ClaimTypes.Email)?.Value
            ?? User.FindFirst(JwtRegisteredClaimNames.Email)?.Value
            ?? string.Empty;
    }

    private Task CriarCategoriasPadrao(string usuarioId) =>
        _context.CriarCategoriasPadraoParaUsuarioAsync(usuarioId);

    // ========== ENDPOINTS PÚBLICOS (REGISTRO) ==========

    [AllowAnonymous]
    [HttpPost("registrar")]
    public async Task<ActionResult<LoginResponseDto>> Registrar([FromBody] RegistroDto dto)
    {
        var usuario = await _authService.Registrar(dto);
        if (usuario == null)
            return BadRequest(new { message = "Email já cadastrado" });

        // Criar categorias padrão para o novo usuário
        await CriarCategoriasPadrao(usuario.Id!);

        // ENVIAR EMAIL DE BOAS-VINDAS (não interrompe o registro se falhar)
        try
        {
            await _emailService.EnviarEmailBoasVindas(usuario.Email!, usuario.NomeCompleto ?? "Usuário", false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro ao enviar email de boas-vindas para {Email}", usuario.Email);
        }

        var isMobile = SessionLifetimePolicy.IsMobileClient(Request);
        var token = _authService.GerarToken(usuario, isMobile);
        var refreshToken = await _authService.GerarERegistrarRefreshToken(usuario.Id!, isMobile: isMobile);
        SetAuthCookies(token, refreshToken.Token, isMobile);

        // Retornar dados completos do usuário
        return Ok(new
        {
            success = true,
            message = "Registro realizado com sucesso",
            usuario = UsuarioMapper.MapearIndividual(usuario)
        });
    }

    [AllowAnonymous]
    [HttpPost("registrar-casal")]
    public async Task<ActionResult<object>> RegistrarCasal([FromBody] RegistroCasalDto dto)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        Usuario? usuario;
        try
        {
            usuario = await _authService.RegistrarCasal(dto);
        }
        catch (EmailsIguaisException ex)
        {
            return BadRequest(new { message = ex.Message });
        }

        if (usuario == null)
            return BadRequest(new { message = "Um dos emails já está cadastrado" });

        await CriarCategoriasPadrao(usuario.Id!);

        // ENVIAR EMAIL DE BOAS-VINDAS PARA AMBAS AS PESSOAS (não interrompe o registro se falhar)
        if (usuario.CasalInfo != null)
        {
            try
            {
                await _emailService.EnviarEmailBoasVindas(
                    usuario.CasalInfo.EmailPessoa1,
                    usuario.CasalInfo.NomeCompletoPessoa1 ?? "Usuário",
                    true);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erro ao enviar email de boas-vindas para pessoa1: {Email}", usuario.CasalInfo.EmailPessoa1);
            }

            try
            {
                await _emailService.EnviarEmailBoasVindas(
                    usuario.CasalInfo.EmailPessoa2,
                    usuario.CasalInfo.NomeCompletoPessoa2 ?? "Usuário",
                    true);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erro ao enviar email de boas-vindas para pessoa2: {Email}", usuario.CasalInfo.EmailPessoa2);
            }
        }

        var isMobile = SessionLifetimePolicy.IsMobileClient(Request);
        var token = _authService.GerarTokenCasal(usuario, "pessoa1", isMobile);
        var refreshToken = await _authService.GerarERegistrarRefreshToken(usuario.Id!, "pessoa1", isMobile);
        SetAuthCookies(token, refreshToken.Token, isMobile);

        // Retornar dados completos do casal
        return Ok(new
        {
            success = true,
            message = "Registro de casal realizado com sucesso",
            usuario = UsuarioMapper.MapearCasal(usuario, "pessoa1")
        });
    }
    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<object>> GetCurrentUser()
    {
        var usuarioId = GetUsuarioId();
        if (string.IsNullOrEmpty(usuarioId))
            return Unauthorized();

        var usuario = await _context.Usuarios.Find(u => u.Id == usuarioId).FirstOrDefaultAsync();
        if (usuario == null)
            return NotFound();

        var usuarioMapeado = usuario.TipoConta == TipoConta.Casal
            ? UsuarioMapper.MapearCasal(usuario, User.FindFirst("PessoaLogada")?.Value)
            : UsuarioMapper.MapearIndividual(usuario);

        return Ok(usuarioMapeado);
    }

    [Authorize]
    [HttpPut("perfil-casal/{id}")]
    public async Task<ActionResult<object>> AtualizarPerfilCasal(string id, [FromBody] AtualizarCasalDto dto)
    {
        if (id != GetUsuarioId())
            return Forbid();

        var usuario = await _context.Usuarios
            .Find(u => u.Id == id && u.TipoConta == TipoConta.Casal)
            .FirstOrDefaultAsync();

        if (usuario == null)
            return NotFound();

        // Check if CasalInfo exists
        if (usuario.CasalInfo == null)
            return BadRequest(new { message = "Informações do casal não encontradas" });

        var update = Builders<Usuario>.Update;
        var updates = new List<UpdateDefinition<Usuario>>();

        // Now safely access CasalInfo properties since we've verified it's not null
        if (!string.IsNullOrWhiteSpace(dto.NomeCompletoPessoa1))
            updates.Add(update.Set(u => u.CasalInfo!.NomeCompletoPessoa1, dto.NomeCompletoPessoa1));

        if (dto.RemoverDataNascimentoPessoa1)
            updates.Add(update.Set(u => u.CasalInfo!.DataNascimentoPessoa1, (DateTime?)null));
        else if (dto.DataNascimentoPessoa1.HasValue)
            updates.Add(update.Set(u => u.CasalInfo!.DataNascimentoPessoa1, dto.DataNascimentoPessoa1.Value));

        if (!string.IsNullOrWhiteSpace(dto.NomeCompletoPessoa2))
            updates.Add(update.Set(u => u.CasalInfo!.NomeCompletoPessoa2, dto.NomeCompletoPessoa2));

        if (dto.RemoverDataNascimentoPessoa2)
            updates.Add(update.Set(u => u.CasalInfo!.DataNascimentoPessoa2, (DateTime?)null));
        else if (dto.DataNascimentoPessoa2.HasValue)
            updates.Add(update.Set(u => u.CasalInfo!.DataNascimentoPessoa2, dto.DataNascimentoPessoa2.Value));

        updates.Add(update.Set(u => u.CasalInfo!.UpdatedAt, DateTime.UtcNow));

        if (updates.Any())
        {
            await _context.Usuarios.UpdateOneAsync(
                u => u.Id == id,
                update.Combine(updates)
            );
            await _cacheService.InvalidateUsuarioCacheAsync(id);
        }

        var usuarioAtualizado = await _context.Usuarios
            .Find(u => u.Id == id)
            .FirstOrDefaultAsync();

        if (usuarioAtualizado == null)
            return NotFound();

        var pessoaLogada = User.FindFirst("PessoaLogada")?.Value;
        return Ok(UsuarioMapper.MapearCasal(usuarioAtualizado, pessoaLogada));

    }

    [Authorize]
    [HttpPut("modo-escuro/{id}")]
    public async Task<IActionResult> AtualizarModoEscuro(string id, [FromBody] ModoEscuroDto dto)
    {
        if (id != GetUsuarioId())
            return Forbid();

        var update = Builders<Usuario>.Update.Set(u => u.ModoEscuro, dto.ModoEscuro);
        var result = await _context.Usuarios.UpdateOneAsync(u => u.Id == id, update);

        if (result.MatchedCount == 0)
            return NotFound();

        return Ok(new { modoEscuro = dto.ModoEscuro });
    }

    [Authorize]
    [HttpPost("alterar-senha")]
    public async Task<IActionResult> AlterarSenha([FromBody] AlterarSenhaDto dto)
    {
        // CORREÇÃO DE SEGURANÇA: o e-mail da conta a ser alterada NUNCA deve vir
        // do corpo da requisição (dto.Email), pois isso permite que qualquer usuário
        // autenticado tente trocar a senha de QUALQUER conta (IDOR), bastando saber
        // a senha atual da vítima. O e-mail correto é sempre o do token JWT do
        // próprio usuário logado.
        var emailAutenticado = GetUsuarioEmailAutenticado();

        if (string.IsNullOrEmpty(emailAutenticado))
            return Unauthorized(new { message = "Não foi possível identificar o usuário autenticado" });

        var usuario = await _authService.ObterUsuarioPorEmail(emailAutenticado);

        if (usuario != null)
        {
            if (string.IsNullOrEmpty(usuario.SenhaHash))
                return BadRequest(new { message = "Esta conta usa login via Google e não possui senha cadastrada. Use 'Recuperar senha' para definir uma senha." });

            if (!BCrypt.Net.BCrypt.Verify(dto.SenhaAtual, usuario.SenhaHash))
                return BadRequest(new { message = "Senha atual incorreta" });

            var novaSenhaHash = BCrypt.Net.BCrypt.HashPassword(dto.NovaSenha);
            var update = Builders<Usuario>.Update
                .Set(u => u.SenhaHash, novaSenhaHash)
                .Set(u => u.RefreshToken, null)
                .Set(u => u.RefreshTokenExpiraEm, null);
            await _context.Usuarios.UpdateOneAsync(u => u.Id == usuario.Id, update);

            // Enviar email de aviso
            await _emailService.EnviarAvisoSenhaAlterada(usuario.Email!, usuario.NomeCompleto ?? "Usuário");

            return Ok(new { message = "Senha alterada com sucesso" });
        }

        var usuarioCasal = await _authService.ObterCasalPorEmail(emailAutenticado);

        if (usuarioCasal?.CasalInfo == null)
            return NotFound();

        if (string.Equals(usuarioCasal.CasalInfo.EmailPessoa1, emailAutenticado, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(usuarioCasal.CasalInfo.SenhaHashPessoa1))
                return BadRequest(new { message = "Esta conta usa login via Google e não possui senha cadastrada." });

            if (!BCrypt.Net.BCrypt.Verify(dto.SenhaAtual, usuarioCasal.CasalInfo.SenhaHashPessoa1))
                return BadRequest(new { message = "Senha atual incorreta" });

            var novaSenhaHash = BCrypt.Net.BCrypt.HashPassword(dto.NovaSenha);
            var update = Builders<Usuario>.Update
                .Set(u => u.CasalInfo!.SenhaHashPessoa1, novaSenhaHash)
                .Set(u => u.CasalInfo!.RefreshTokenPessoa1, null)
                .Set(u => u.CasalInfo!.RefreshTokenExpiraEmPessoa1, null);
            await _context.Usuarios.UpdateOneAsync(u => u.Id == usuarioCasal.Id, update);

            // Enviar email de aviso para a pessoa que alterou
            await _emailService.EnviarAvisoSenhaAlterada(usuarioCasal.CasalInfo.EmailPessoa1, usuarioCasal.CasalInfo.NomeCompletoPessoa1 ?? "Usuário");
        }
        else if (string.Equals(usuarioCasal.CasalInfo.EmailPessoa2, emailAutenticado, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(usuarioCasal.CasalInfo.SenhaHashPessoa2))
                return BadRequest(new { message = "Esta conta usa login via Google e não possui senha cadastrada." });

            if (!BCrypt.Net.BCrypt.Verify(dto.SenhaAtual, usuarioCasal.CasalInfo.SenhaHashPessoa2))
                return BadRequest(new { message = "Senha atual incorreta" });

            var novaSenhaHash = BCrypt.Net.BCrypt.HashPassword(dto.NovaSenha);
            var update = Builders<Usuario>.Update
                .Set(u => u.CasalInfo!.SenhaHashPessoa2, novaSenhaHash)
                .Set(u => u.CasalInfo!.RefreshTokenPessoa2, null)
                .Set(u => u.CasalInfo!.RefreshTokenExpiraEmPessoa2, null);
            await _context.Usuarios.UpdateOneAsync(u => u.Id == usuarioCasal.Id, update);

            // Enviar email de aviso para a pessoa que alterou
            await _emailService.EnviarAvisoSenhaAlterada(usuarioCasal.CasalInfo.EmailPessoa2, usuarioCasal.CasalInfo.NomeCompletoPessoa2 ?? "Usuário");
        }
        else
        {
            return NotFound();
        }

        return Ok(new { message = "Senha alterada com sucesso" });
    }

    [Authorize]
    [HttpPut("lista-publica")]
    public async Task<ActionResult<object>> ConfigurarListaPublica([FromBody] ConfigurarListaPublicaDto dto)
    {
        var usuarioId = GetUsuarioId();
        if (string.IsNullOrEmpty(usuarioId))
            return Unauthorized();

        var usuario = await _context.Usuarios.Find(u => u.Id == usuarioId).FirstOrDefaultAsync();
        if (usuario == null)
            return NotFound(new { message = "Usuário não encontrado" });

        var update = Builders<Usuario>.Update
            .Set(u => u.ListaPublicaAtiva, dto.Ativa);
            
        // Se ativou e não tem slug ou se o slug antigo não for numérico, gera um aleatório numérico fixo
        bool needsNewSlug = string.IsNullOrEmpty(usuario.SlugListaPublica) || !int.TryParse(usuario.SlugListaPublica, out _);
        if (dto.Ativa && needsNewSlug)
        {
            var random = new Random();
            var newSlug = random.Next(10000, 99999).ToString();
            
            // Garante unicidade
            while (await _context.Usuarios.Find(u => u.SlugListaPublica == newSlug && u.Id != usuarioId).AnyAsync())
            {
                newSlug = random.Next(10000, 99999).ToString();
            }
            update = update.Set(u => u.SlugListaPublica, newSlug);
        }

        await _context.Usuarios.UpdateOneAsync(u => u.Id == usuarioId, update);

        // Retorna o usuário atualizado
        usuario = await _context.Usuarios.Find(u => u.Id == usuarioId).FirstOrDefaultAsync();
        
        string? emailAutenticado = GetUsuarioEmailAutenticado();
        var pessoaLogada = User.FindFirst("PessoaLogada")?.Value
            ?? (string.Equals(usuario!.CasalInfo?.EmailPessoa2, emailAutenticado, StringComparison.OrdinalIgnoreCase) ? "pessoa2" : "pessoa1");
        var usuarioMapeado = usuario!.IsCasal
            ? UsuarioMapper.MapearCasal(usuario, pessoaLogada)
            : UsuarioMapper.MapearIndividual(usuario);

        return Ok(new
        {
            success = true,
            message = "Configuração de lista pública atualizada",
            usuario = usuarioMapeado
        });
    }

    [Authorize]
    [HttpPut("perfil")]
    public async Task<ActionResult<object>> AtualizarPerfil([FromBody] AtualizarPerfilDto dto)
    {
        var usuarioId = GetUsuarioId();
        if (string.IsNullOrEmpty(usuarioId))
            return Unauthorized();

        var usuario = await _context.Usuarios
            .Find(u => u.Id == usuarioId)
            .FirstOrDefaultAsync();

        if (usuario == null)
            return NotFound(new { message = "Usuário não encontrado" });

        var update = Builders<Usuario>.Update;
        var updates = new List<UpdateDefinition<Usuario>>();

        if (usuario.TipoConta == TipoConta.Individual)
        {
            if (!string.IsNullOrWhiteSpace(dto.NomeCompleto))
                updates.Add(update.Set(u => u.NomeCompleto, dto.NomeCompleto));

            if (dto.RemoverDataNascimento)
                updates.Add(update.Set(u => u.DataNascimento, (DateTime?)null));
            else if (dto.DataNascimento.HasValue)
                updates.Add(update.Set(u => u.DataNascimento, dto.DataNascimento.Value));
        }

        if (dto.MetaGlobalEnxoval.HasValue)
            updates.Add(update.Set(u => u.MetaGlobalEnxoval, dto.MetaGlobalEnxoval.Value));

        if (dto.DataMudanca.HasValue)
            updates.Add(update.Set(u => u.DataMudanca, dto.DataMudanca.Value));

        if (dto.CidadeMudanca != null)
            updates.Add(update.Set(u => u.CidadeMudanca, dto.CidadeMudanca));

        if (dto.LatitudeMudanca.HasValue)
            updates.Add(update.Set(u => u.LatitudeMudanca, dto.LatitudeMudanca.Value));

        if (dto.LongitudeMudanca.HasValue)
            updates.Add(update.Set(u => u.LongitudeMudanca, dto.LongitudeMudanca.Value));

        if (updates.Any())
        {
            await _context.Usuarios.UpdateOneAsync(
                u => u.Id == usuarioId,
                update.Combine(updates)
            );

            await _cacheService.InvalidateUsuarioCacheAsync(usuarioId);
        }

        var usuarioAtualizado = await _context.Usuarios
            .Find(u => u.Id == usuarioId)
            .FirstOrDefaultAsync();

        var usuarioMapeado = usuarioAtualizado!.TipoConta == TipoConta.Casal
            ? UsuarioMapper.MapearCasal(usuarioAtualizado, User.FindFirst("PessoaLogada")?.Value)
            : UsuarioMapper.MapearIndividual(usuarioAtualizado);

        return Ok(usuarioMapeado);
    }

    [Authorize]
    [HttpPut("data-mudanca")]
    public async Task<IActionResult> AtualizarDataMudanca([FromBody] AtualizarDataMudancaDto dto)
    {
        var usuarioId = GetUsuarioId();
        if (string.IsNullOrEmpty(usuarioId))
            return Unauthorized();

        var update = Builders<Usuario>.Update
            .Set(u => u.DataMudanca, dto.DataMudanca)
            .Set(u => u.CidadeMudanca, dto.CidadeMudanca)
            .Set(u => u.LatitudeMudanca, dto.LatitudeMudanca)
            .Set(u => u.LongitudeMudanca, dto.LongitudeMudanca);

        await _context.Usuarios.UpdateOneAsync(u => u.Id == usuarioId, update);
        await _cacheService.InvalidateUsuarioCacheAsync(usuarioId);

        var usuarioAtualizado = await _context.Usuarios.Find(u => u.Id == usuarioId).FirstOrDefaultAsync();
        if (usuarioAtualizado == null) return NotFound();

        var usuarioMapeado = usuarioAtualizado.TipoConta == TipoConta.Casal
            ? UsuarioMapper.MapearCasal(usuarioAtualizado, User.FindFirst("PessoaLogada")?.Value)
            : UsuarioMapper.MapearIndividual(usuarioAtualizado);

        return Ok(usuarioMapeado);
    }

    [Authorize]
    [HttpPut("notificacoes")]
    public async Task<IActionResult> AtualizarNotificacoes([FromBody] NotificacoesDto dto)
    {
        var usuarioId = GetUsuarioId();
        if (string.IsNullOrEmpty(usuarioId))
            return Unauthorized();

        var usuario = await _context.Usuarios.Find(u => u.Id == usuarioId).FirstOrDefaultAsync();
        if (usuario == null)
            return NotFound();

        if (usuario.TipoConta == TipoConta.Individual)
        {
            var update = Builders<Usuario>.Update.Set(u => u.ReceberNotificacoes, dto.ReceberNotificacoes);
            await _context.Usuarios.UpdateOneAsync(u => u.Id == usuarioId, update);
        }
        else if (usuario.TipoConta == TipoConta.Casal && usuario.CasalInfo != null)
        {
            var pessoaAlvo = dto.PessoaId?.ToString() ?? User.FindFirst("PessoaLogada")?.Value;
            UpdateDefinition<Usuario> update;

            if (pessoaAlvo == "2" || pessoaAlvo == "pessoa2")
                update = Builders<Usuario>.Update.Set(u => u.CasalInfo!.ReceberNotificacoesPessoa2, dto.ReceberNotificacoes);
            else
                update = Builders<Usuario>.Update.Set(u => u.CasalInfo!.ReceberNotificacoesPessoa1, dto.ReceberNotificacoes);

            await _context.Usuarios.UpdateOneAsync(u => u.Id == usuarioId, update);
        }

        return Ok(new { receberNotificacoes = dto.ReceberNotificacoes });
    }


    [Authorize]
    [HttpDelete("usuario/{id}")]
    public async Task<IActionResult> ExcluirConta(string id)
    {
        if (id != GetUsuarioId()) return Forbid();

        // Buscar usuário antes de excluir para ter os dados do email
        var usuario = await _context.Usuarios.Find(u => u.Id == id).FirstOrDefaultAsync();

        if (usuario == null)
            return NotFound();

        // Salvar dados para enviar email após exclusão
        var email = usuario.Email;
        var nome = usuario.NomeCompleto ?? "Usuário";
        var isCasal = usuario.IsCasal;
        var casalInfo = usuario.CasalInfo;

        // Limpar imagens no Cloudinary antes de excluir os itens
        var publicIds = await _context.Itens
            .Find(i => i.UsuarioId == id && i.FotoPublicId != null && i.FotoPublicId != "")
            .Project(i => i.FotoPublicId!)
            .ToListAsync();
        foreach (var publicId in publicIds)
        {
            await _cloudinaryService.DeleteImageAsync(publicId);
        }

        // Deletar itens, categorias e registros de preço do usuário antes de deletar o usuário
        await Task.WhenAll(
            _context.Itens.DeleteManyAsync(i => i.UsuarioId == id),
            _context.Categorias.DeleteManyAsync(c => c.UsuarioId == id),
            _context.RegistrosPreco.DeleteManyAsync(r => r.UsuarioId == id)
        );

        var result = await _context.Usuarios.DeleteOneAsync(u => u.Id == id);

        if (result.DeletedCount == 0)
            return NotFound();

        await _cacheService.InvalidateUsuarioCacheAsync(id);
        ClearAuthCookies();

        // ENVIAR EMAIL DE CONFIRMAÇÃO DE EXCLUSÃO (ASSÍNCRONO, NÃO BLOQUEIA A RESPOSTA)
        {
            try
            {
                if (!string.IsNullOrEmpty(email))
                {
                    // Para conta individual
                    await _emailService.EnviarEmailExclusaoConta(email, nome, false);
                }
                else if (isCasal && casalInfo != null)
                {
                    // Para conta casal, enviar para ambas as pessoas
                    if (!string.IsNullOrEmpty(casalInfo.EmailPessoa1))
                        await _emailService.EnviarEmailExclusaoConta(casalInfo.EmailPessoa1, casalInfo.NomeCompletoPessoa1 ?? "Usuário", true);

                    if (!string.IsNullOrEmpty(casalInfo.EmailPessoa2))
                        await _emailService.EnviarEmailExclusaoConta(casalInfo.EmailPessoa2, casalInfo.NomeCompletoPessoa2 ?? "Usuário", true);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erro ao enviar email de exclusão para {Email}", email);
            }
        }

        return Ok(new { message = "Conta excluída com sucesso" });
    }

    // ========== CONVITE DE PARCEIRO ==========

    [Authorize]
    [HttpPost("convite")]
    public async Task<ActionResult<ConviteResponseDto>> CriarConvite([FromBody] CriarConviteDto dto)
    {
        var usuarioId = GetUsuarioId();
        if (string.IsNullOrEmpty(usuarioId))
            return Unauthorized();

        var usuario = await _context.Usuarios.Find(u => u.Id == usuarioId).FirstOrDefaultAsync();
        if (usuario == null)
            return NotFound();

        // Verificar se já é conta casal
        if (usuario.TipoConta == TipoConta.Casal)
            return BadRequest(new { message = "Esta conta já é uma conta de casal" });

        var emailParceiroNormalizado = (dto.EmailParceiro ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(emailParceiroNormalizado))
            return BadRequest(new { message = "Informe um e-mail válido para o parceiro" });

        if (string.Equals(usuario.Email?.Trim(), emailParceiroNormalizado, StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { message = "Você não pode convidar o próprio e-mail" });

        // Verificar se o email do parceiro já está cadastrado em conta casal
        var parceiroExistente = await _context.Usuarios
            .Find(u => u.Email == emailParceiroNormalizado ||
                      (u.CasalInfo != null &&
                       (u.CasalInfo.EmailPessoa1 == emailParceiroNormalizado ||
                        u.CasalInfo.EmailPessoa2 == emailParceiroNormalizado)))
            .FirstOrDefaultAsync();
        
        if (parceiroExistente != null && parceiroExistente.TipoConta == TipoConta.Casal)
            return BadRequest(new { message = "Este email já pertence a uma conta de casal" });

        // Gerar token de convite
        var token = Guid.NewGuid().ToString("N");
        var expiraEm = DateTime.UtcNow.AddDays(7); // Convite válido por 7 dias

        // Salvar convite no usuário
        var update = Builders<Usuario>.Update
            .Set(u => u.ConviteParceiroToken, token)
            .Set(u => u.ConviteParceiroEmail, emailParceiroNormalizado)
            .Set(u => u.ConviteParceiroExpiraEm, expiraEm);

        await _context.Usuarios.UpdateOneAsync(u => u.Id == usuarioId, update);

        // Gerar link do app
        var envFrontendUrl = Environment.GetEnvironmentVariable("FRONTEND_URL");
        var frontendUrl = !string.IsNullOrEmpty(envFrontendUrl) ? envFrontendUrl : "https://casalplanner.vercel.app";
        var linkApp = $"{frontendUrl.TrimEnd('/')}/perfil";

        // Enviar email de convite
        try
        {
            var enviado = await _emailService.EnviarEmailConviteParceiro(
                emailParceiroNormalizado,
                usuario.NomeCompleto ?? "Um usuário",
                linkApp,
                expiraEm);

            if (!enviado)
            {
                return BadRequest(new { message = "Falha ao enviar o email de convite (modo sandbox?). Verifique o endereço." });
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro ao enviar email de convite para {Email}", dto.EmailParceiro);
            return BadRequest(new { message = "Falha ao enviar o email de convite." });
        }

        return Ok(new ConviteResponseDto
        {
            Token = token,
            LinkConvite = linkApp,
            ExpiraEm = expiraEm
        });
    }

    [AllowAnonymous]
    [HttpGet("convite/{token}")]
    public async Task<ActionResult> ObterInfoConvite(string token)
    {
        var usuario = await _context.Usuarios
            .Find(u => u.ConviteParceiroToken == token)
            .FirstOrDefaultAsync();

        if (usuario == null)
            return NotFound(new { message = "Convite não encontrado ou inválido" });

        if (usuario.ConviteParceiroExpiraEm < DateTime.UtcNow)
            return BadRequest(new { message = "Convite expirado" });

        return Ok(new { 
            nomeConvidante = usuario.NomeCompleto ?? "Alguém",
            emailConvidante = usuario.Email ?? string.Empty
        });
    }

    [Authorize]
    [HttpGet("meus-convites")]
    public async Task<ActionResult> ObterMeusConvites()
    {
        var email = GetUsuarioEmailAutenticado();
        if (string.IsNullOrEmpty(email)) return Unauthorized();

        var convites = await _context.Usuarios
            .Find(u => u.ConviteParceiroEmail == email && u.ConviteParceiroExpiraEm > DateTime.UtcNow)
            .ToListAsync();

        var result = convites.Select(u => new
        {
            token = u.ConviteParceiroToken,
            nomeConvidante = u.NomeCompleto ?? "Alguém",
            emailConvidante = u.Email ?? string.Empty,
            expiraEm = u.ConviteParceiroExpiraEm
        });

        return Ok(result);
    }

    [Authorize]
    [HttpPost("aceitar-convite")]
    public async Task<ActionResult> AceitarConvite([FromBody] AceitarConviteDto dto)
    {
        var usuarioIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(usuarioIdClaim)) return Unauthorized();
        
        var invitedUser = await _context.Usuarios.Find(u => u.Id == usuarioIdClaim).FirstOrDefaultAsync();
        if (invitedUser == null) return Unauthorized();

        if (invitedUser.TipoConta == TipoConta.Casal)
            return BadRequest(new { message = "Você já está em uma conta de casal e não pode ser vinculado novamente." });

        // Buscar usuário que convidou (A)
        var inviter = await _context.Usuarios
            .Find(u => u.ConviteParceiroToken == dto.Token)
            .FirstOrDefaultAsync();

        if (inviter == null)
            return NotFound(new { message = "Convite não encontrado" });

        if (inviter.Id == invitedUser.Id)
            return BadRequest(new { message = "Você não pode aceitar o próprio convite." });

        if (inviter.ConviteParceiroExpiraEm < DateTime.UtcNow)
            return BadRequest(new { message = "Convite expirado" });

        if (inviter.TipoConta == TipoConta.Casal)
            return BadRequest(new { message = "Este convite já foi aceito" });

        var emailParceiro = inviter.ConviteParceiroEmail;
        if (string.IsNullOrEmpty(emailParceiro))
            return BadRequest(new { message = "Email do parceiro não encontrado no convite" });

        if (!string.Equals(invitedUser.Email?.Trim(), emailParceiro.Trim(), StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { message = "Este convite foi enviado para outro endereço de e-mail." });

        // Criar estrutura de casal com os dados de B (invitedUser)
        var casalInfo = new CasalInfo
        {
            NomeCompletoPessoa1 = inviter.NomeCompleto ?? string.Empty,
            EmailPessoa1 = inviter.Email ?? string.Empty,
            DataNascimentoPessoa1 = inviter.DataNascimento,
            SenhaHashPessoa1 = inviter.SenhaHash ?? string.Empty,
            
            NomeCompletoPessoa2 = invitedUser.NomeCompleto ?? string.Empty,
            EmailPessoa2 = invitedUser.Email ?? emailParceiro,
            DataNascimentoPessoa2 = invitedUser.DataNascimento,
            SenhaHashPessoa2 = invitedUser.SenhaHash ?? string.Empty,
            
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        // Atualizar inviter (limpa Email individual para que Login busque por CasalInfo)
        var updateInviter = Builders<Usuario>.Update
            .Set(u => u.TipoConta, TipoConta.Casal)
            .Set(u => u.IsCasal, true)
            .Set(u => u.Email, string.Empty)
            .Set(u => u.RefreshToken, null)
            .Set(u => u.RefreshTokenExpiraEm, null)
            .Set(u => u.CasalInfo, casalInfo)
            .Set(u => u.ConviteParceiroToken, null)
            .Set(u => u.ConviteParceiroEmail, null)
            .Set(u => u.ConviteParceiroExpiraEm, null);

        await _context.Usuarios.UpdateOneAsync(u => u.Id == inviter.Id, updateInviter);

        // Migrar dados se solicitado
        if (dto.MigrarDados)
        {
            var updateCats = Builders<Categoria>.Update
                .Set(c => c.UsuarioId, inviter.Id)
                .Set(c => c.IsPadrao, false);
            await _context.Categorias.UpdateManyAsync(c => c.UsuarioId == invitedUser.Id, updateCats);

            var updateItems = Builders<Item>.Update.Set(i => i.UsuarioId, inviter.Id);
            await _context.Itens.UpdateManyAsync(i => i.UsuarioId == invitedUser.Id, updateItems);

            var updatePrecos = Builders<RegistroPrecoFoto>.Update.Set(rp => rp.UsuarioId, inviter.Id);
            await _context.RegistrosPreco.UpdateManyAsync(rp => rp.UsuarioId == invitedUser.Id, updatePrecos);
        }

        // Deletar a conta antiga de B
        await _context.Usuarios.DeleteOneAsync(u => u.Id == invitedUser.Id);
        await _cacheService.InvalidateUsuarioCacheAsync(inviter.Id!);
        await _cacheService.InvalidateUsuarioCacheAsync(invitedUser.Id!);

        // Gerar novo token para B (agora como pessoa2 na conta de A)
        var updatedInviter = await _context.Usuarios.Find(u => u.Id == inviter.Id).FirstOrDefaultAsync();
        var isMobile = SessionLifetimePolicy.IsMobileClient(Request);
        var newToken = _authService.GerarTokenCasal(updatedInviter!, "pessoa2", isMobile);
        var refreshToken = await _authService.GerarERegistrarRefreshToken(updatedInviter!.Id!, "pessoa2", isMobile);
        SetAuthCookies(newToken, refreshToken.Token, isMobile);

        return Ok(new { 
            message = "Contas vinculadas com sucesso!",
            token = newToken,
            usuario = UsuarioMapper.MapearCasal(updatedInviter, "pessoa2")
        });
    }

    // ========== PUSH NOTIFICATIONS ==========

    [HttpGet("push/vapidPublicKey")]
    [AllowAnonymous]
    public IActionResult GetVapidPublicKey([FromServices] IConfiguration config)
    {
        var publicKey = config["Vapid:PublicKey"];
        if (string.IsNullOrEmpty(publicKey))
            return NotFound(new { message = "VAPID configuration is missing." });
        return Ok(new { publicKey });
    }

    [HttpPost("push/subscribe")]
    [Authorize]
    public async Task<IActionResult> Subscribe([FromBody] PushSubscriptionDto dto)
    {
        var uid = GetUsuarioId();
        if (string.IsNullOrEmpty(uid)) return Unauthorized();

        if (!await UrlSecurityHelper.IsSafePublicHttpUrlAsync(dto.Endpoint, requireHttps: true))
            return BadRequest(new { message = "Endpoint de notificação push inválido." });

        var usuario = await _authService.ObterUsuarioPorId(uid);
        if (usuario == null) return NotFound();

        // Check who is logged in (Pessoa 1 or Pessoa 2) by email
        var email = GetUsuarioEmailAutenticado();
        int pessoaId = 1;
        if (usuario.IsCasal && usuario.CasalInfo != null && usuario.CasalInfo.EmailPessoa2 == email)
        {
            pessoaId = 2;
        }

        // Remove if exists
        usuario.PushSubscriptions ??= new List<PushSubscriptionInfo>();
        usuario.PushSubscriptions.RemoveAll(p => p.Endpoint == dto.Endpoint);

        usuario.PushSubscriptions.Add(new PushSubscriptionInfo
        {
            Endpoint = dto.Endpoint,
            P256dh = dto.P256dh,
            Auth = dto.Auth,
            PessoaId = pessoaId
        });

        var update = Builders<Usuario>.Update.Set(u => u.PushSubscriptions, usuario.PushSubscriptions);
        await _context.Usuarios.UpdateOneAsync(u => u.Id == uid, update);

        return Ok(new { message = "Push subscription saved." });
    }
}
