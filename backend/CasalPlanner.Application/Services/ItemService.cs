using CasalPlanner.Domain.Entities;
using CasalPlanner.Application.DTOs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Caching.Memory;
using CasalPlanner.Application.Interfaces;
using System.Threading.Tasks;
using System.Collections.Generic;
using System;

namespace CasalPlanner.Application.Services
{
    public class ItemService : IItemService
    {
        private readonly IItemRepository _itemRepository;
        private readonly IUsuarioRepository _usuarioRepository;
        private readonly IPushService _pushService;
        private readonly ILogger<ItemService> _logger;
        private readonly IEmailService _emailService;
        private readonly IMemoryCache _cache;
        private readonly IScrapeDoService _scrapeDoService;
        private readonly ICacheService? _cacheService;
        private readonly ITikTokPreviewService? _tikTokPreviewService;

        public ItemService(
            IItemRepository itemRepository,
            IUsuarioRepository usuarioRepository,
            IPushService pushService, 
            ILogger<ItemService> logger,
            IEmailService emailService,
            IMemoryCache cache,
            IScrapeDoService scrapeDoService,
            ICacheService? cacheService = null,
            ITikTokPreviewService? tikTokPreviewService = null)
        {
            _itemRepository = itemRepository;
            _usuarioRepository = usuarioRepository;
            _pushService = pushService;
            _logger = logger;
            _emailService = emailService;
            _cache = cache;
            _scrapeDoService = scrapeDoService;
            _cacheService = cacheService;
            _tikTokPreviewService = tikTokPreviewService;
        }

        public async Task<List<Item>> GetItensByUsuarioId(string usuarioId)
        {
            var cacheKey = $"casal:itens:{usuarioId}";
            if (_cacheService != null)
            {
                var cached = await _cacheService.GetAsync<List<Item>>(cacheKey);
                if (cached != null)
                {
                    _logger.LogInformation("⚡ [CACHE HIT] Itens retornados do Redis para {UsuarioId}", usuarioId);
                    return cached;
                }
            }

            var itens = await _itemRepository.GetByUsuarioIdAsync(usuarioId);
            if (_cacheService != null && itens != null)
            {
                await _cacheService.SetAsync(cacheKey, itens, TimeSpan.FromHours(24));
            }
            return itens ?? new List<Item>();
        }

        public async Task<PagedResult<Item>> GetItensPaginated(string usuarioId, string? categoriaId, string? busca, string? status, string? pagamento, int? responsavelId, int page, int pageSize)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 100);
            var (items, totalCount) = await _itemRepository.GetPaginatedAsync(usuarioId, categoriaId, busca, status, pagamento, responsavelId, page, pageSize);

            return new PagedResult<Item>
            {
                Items = items,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            };
        }

        public async Task<Item?> GetItemById(string id, string usuarioId)
        {
            return await _itemRepository.GetByIdAsync(id, usuarioId);
        }

        public async Task<Item> CriarItem(CriarItemDto dto, string usuarioId, string emailAutenticado)
        {
            var key = dto.IdempotencyKey?.Trim();
            if (!string.IsNullOrWhiteSpace(key))
            {
                var inFlightKey = $"idemp_item_{usuarioId}_{key}";
                if (_cache.TryGetValue(inFlightKey, out Item? cachedItem) && cachedItem != null)
                {
                    _logger.LogInformation("Item com IdempotencyKey '{Key}' retornado da memória para usuário {UsuarioId}.", key, usuarioId);
                    return cachedItem;
                }

                var existingByKey = await _itemRepository.GetByIdempotencyKeyAsync(usuarioId, key);
                if (existingByKey != null)
                {
                    _logger.LogInformation("Item com IdempotencyKey '{Key}' já existe no banco ({Id}). Retornando existente sem duplicar.", key, existingByKey.Id);
                    _cache.Set(inFlightKey, existingByKey, TimeSpan.FromSeconds(30));
                    return existingByKey;
                }
            }

            var nomeTrim = (dto.Nome ?? string.Empty).Trim().ToLowerInvariant();
            var dedupCacheKey = $"dedup_item_{usuarioId}_{nomeTrim}_{dto.CategoriaId}_{dto.Preco}";
            if (_cache.TryGetValue(dedupCacheKey, out Item? recentCached) && recentCached != null)
            {
                _logger.LogInformation("Duplicata rápida detectada no cache de memória para {UsuarioId} ('{Nome}', R$ {Preco}). Retornando existente.", usuarioId, dto.Nome, dto.Preco);
                return recentCached;
            }

            var recentDuplicate = await _itemRepository.GetRecentDuplicateAsync(usuarioId, dto.Nome, dto.CategoriaId, dto.Preco, TimeSpan.FromSeconds(4));
            if (recentDuplicate != null)
            {
                _logger.LogInformation("Item duplicado recente detectado no banco para {UsuarioId} ('{Nome}', R$ {Preco}). Retornando existente.", usuarioId, dto.Nome, dto.Preco);
                _cache.Set(dedupCacheKey, recentDuplicate, TimeSpan.FromSeconds(5));
                return recentDuplicate;
            }

            if (dto.DivisaoPagamento != null)
            {
                var soma = dto.DivisaoPagamento.ValorPessoa1 + dto.DivisaoPagamento.ValorPessoa2;
                if (Math.Abs(soma - (dto.Preco * dto.Quantidade)) > 0.01m)
                {
                    throw new ArgumentException("A soma da divisão de pagamento deve ser igual ao valor total do item (Preço x Quantidade).");
                }
            }

            var nomeFinal = dto.Nome ?? string.Empty;
            var linkProdutoFinal = dto.LinkProduto ?? string.Empty;
            if (!string.IsNullOrEmpty(linkProdutoFinal) && (linkProdutoFinal.Contains("google.com") || linkProdutoFinal.Contains("serpapi")))
            {
                try
                {
                    _logger.LogInformation("Resolvendo link direto com Scrape.do antes de salvar: {Produto} / {Loja}", nomeFinal, dto.Loja);
                    var resolvedLink = await _scrapeDoService.GetDirectStoreLinkAsync(nomeFinal, dto.Loja ?? "", linkProdutoFinal);
                    if (!string.IsNullOrEmpty(resolvedLink) && resolvedLink != linkProdutoFinal)
                    {
                        linkProdutoFinal = resolvedLink;
                        _logger.LogInformation("Link direto salvo: {Link}", linkProdutoFinal);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Falha ao resolver link com Scrape.do para {Produto}", nomeFinal);
                }
            }

            var item = new Item
            {
                IdempotencyKey = key,
                Nome = nomeFinal,
                Marca = dto.Marca ?? string.Empty,
                Preco = dto.Preco,
                Quantidade = dto.Quantidade,
                CategoriaId = dto.CategoriaId,
                Pagamento = dto.Pagamento ?? string.Empty,
                Prioridade = dto.Prioridade ?? "normal",
                UsuarioId = usuarioId,
                Comprado = dto.Comprado,
                CreatedAt = DateTime.UtcNow,
                Loja = dto.Loja ?? string.Empty,
                LinkProduto = linkProdutoFinal,
                FotoUrl = dto.FotoUrl ?? string.Empty,
                FotoPublicId = dto.FotoPublicId,
                VideoUrl = dto.VideoUrl,
                VideoThumbnail = dto.VideoThumbnail,
                Origem = dto.Origem ?? "comprado",
                OrigemDescricao = dto.OrigemDescricao,
                Parcelas = dto.Parcelas,
                JurosMensal = dto.JurosMensal,
                Variantes = dto.Variantes ?? new List<string>(),
                VarianteSelecionadaId = dto.VarianteSelecionadaId,
                ResponsavelId = dto.ResponsavelId,
                DivisaoPagamento = dto.DivisaoPagamento != null ? new DivisaoPagamento
                {
                    ValorPessoa1 = dto.DivisaoPagamento.ValorPessoa1,
                    ValorPessoa2 = dto.DivisaoPagamento.ValorPessoa2
                } : null,
                DataCompra = dto.DataCompra
            };

            // Busca automática de vídeo de demonstração caso não tenha sido informado
            if (string.IsNullOrWhiteSpace(item.VideoUrl) && !string.IsNullOrWhiteSpace(dto.Nome) && _tikTokPreviewService != null)
            {
                try
                {
                    using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(3));
                    var videos = await _tikTokPreviewService.BuscarVideosAsync(dto.Nome, cts.Token);
                    if (videos != null && videos.Count > 0)
                    {
                        var best = videos.FirstOrDefault(v => EhVideoRelevante(v.Title, dto.Nome));
                        if (best != null)
                        {
                            item.VideoUrl = best.VideoUrl;
                            item.VideoThumbnail = best.ThumbnailUrl;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Busca automática de vídeo falhou para {Produto}", dto.Nome);
                }
            }

            await _itemRepository.CreateAsync(item);

            _cache.Set(dedupCacheKey, item, TimeSpan.FromSeconds(5));
            if (!string.IsNullOrWhiteSpace(key))
            {
                _cache.Set($"idemp_item_{usuarioId}_{key}", item, TimeSpan.FromSeconds(30));
            }

            var usuario = await _usuarioRepository.GetByIdAsync(usuarioId);
            if (usuario != null && usuario.IsCasal)
            {
                int currentPessoaId = (usuario.CasalInfo?.EmailPessoa2 == emailAutenticado) ? 2 : 1;
                var itemNome = item.Nome ?? string.Empty;
                await NotificarParceiroAsync(
                    usuario, 
                    currentPessoaId, 
                    "Novo Item Adicionado", 
                    "Um novo item foi adicionado: " + itemNome, 
                    "email_throttle", 
                    itemNome,
                    item);
            }

            if (_cacheService != null)
            {
                await _cacheService.InvalidateUsuarioCacheAsync(usuarioId);
            }

            return item;
        }

        public async Task<Item?> AtualizarItem(string id, AtualizarItemDto dto, string usuarioId, string emailAutenticado)
        {
            var itemAtual = await _itemRepository.GetByIdAsync(id, usuarioId);
            if (itemAtual == null) return null;

            if (dto.DivisaoPagamento != null)
            {
                var precoFinal = dto.Preco ?? itemAtual.Preco;
                var qtdFinal = dto.Quantidade ?? itemAtual.Quantidade;
                var soma = dto.DivisaoPagamento.ValorPessoa1 + dto.DivisaoPagamento.ValorPessoa2;
                if (Math.Abs(soma - (precoFinal * qtdFinal)) > 0.01m)
                {
                    throw new ArgumentException("A soma da divisão de pagamento deve ser igual ao valor total do item (Preço x Quantidade).");
                }
            }

            var atualizado = await _itemRepository.UpdateAsync(id, usuarioId, dto, itemAtual);
            if (atualizado != null && _cacheService != null)
            {
                await _cacheService.InvalidateUsuarioCacheAsync(usuarioId);
            }
            return atualizado;
        }

        public async Task<Item?> AtualizarComprado(string id, bool comprado, string usuarioId, string emailAutenticado)
        {
            var itemAtual = await _itemRepository.GetByIdAsync(id, usuarioId);
            if (itemAtual == null) return null;

            Item? itemResult = null;

            // Se o item foi prometido por um convidado e o casal confirmou o recebimento
            if (itemAtual.Origem == "prometido" && comprado)
            {
                itemAtual.Comprado = true;
                itemAtual.Origem = "presente";
                itemAtual.DataCompra = DateTime.UtcNow;
                itemAtual.UpdatedAt = DateTime.UtcNow;
                itemResult = await _itemRepository.UpdateRawAsync(itemAtual);
            }
            // Se o item era presente e o casal desmarcou, volta para prometido
            else if (itemAtual.Origem == "presente" && !comprado)
            {
                itemAtual.Comprado = false;
                itemAtual.Origem = "prometido";
                itemAtual.DataCompra = null;
                itemAtual.UpdatedAt = DateTime.UtcNow;
                itemResult = await _itemRepository.UpdateRawAsync(itemAtual);
            }
            else
            {
                itemResult = await _itemRepository.UpdateCompradoAsync(id, usuarioId, comprado);
            }

            if (itemResult != null)
            {
                if (_cacheService != null)
                {
                    await _cacheService.InvalidateUsuarioCacheAsync(usuarioId);
                }

                if (comprado)
                {
                    var usuario = await _usuarioRepository.GetByIdAsync(usuarioId);
                    if (usuario != null && usuario.IsCasal)
                    {
                        int currentPessoaId = (usuario.CasalInfo?.EmailPessoa2 == emailAutenticado) ? 2 : 1;
                        var itemNome = itemResult.Nome;
                        await NotificarParceiroAsync(
                            usuario, 
                            currentPessoaId, 
                            "Item Comprado", 
                            "O item '" + itemNome + "' foi marcado como comprado.", 
                            "email_throttle", 
                            itemNome,
                            itemResult);
                    }
                }
            }

            return itemResult;
        }

        public async Task<bool> DeletarItem(string id, string usuarioId)
        {
            var deletado = await _itemRepository.DeleteAsync(id, usuarioId);
            if (deletado && _cacheService != null)
            {
                await _cacheService.InvalidateUsuarioCacheAsync(usuarioId);
            }
            return deletado;
        }

        public async Task<List<Item>> GetItensByCategoria(string categoriaId, string usuarioId)
        {
            return await _itemRepository.GetByCategoriaAsync(categoriaId, usuarioId);
        }

        private async Task NotificarParceiroAsync(
            Usuario usuario,
            int currentPessoaId,
            string tituloPush,
            string mensagem,
            string cacheKeyPrefix,
            string itemNome,
            Item? item = null)
        {
            if (usuario == null || !usuario.IsCasal) return;

            // Verificar se o parceiro deseja receber notificações
            bool receberNotificacoesParceiro = currentPessoaId == 1 
                ? (usuario.CasalInfo?.ReceberNotificacoesPessoa2 ?? true) 
                : (usuario.CasalInfo?.ReceberNotificacoesPessoa1 ?? true);

            if (!receberNotificacoesParceiro) return;

            try
            {
                await _pushService.SendPushToPartnerAsync(usuario, currentPessoaId,
                    tituloPush,
                    mensagem);

                var cacheKey = $"{cacheKeyPrefix}_{usuario.Id}";
                if (!_cache.TryGetValue(cacheKey, out _))
                {
                    string emailParceiro = currentPessoaId == 1 ? usuario.CasalInfo?.EmailPessoa2 ?? "" : usuario.CasalInfo?.EmailPessoa1 ?? "";
                    string nomeLogado = currentPessoaId == 1 ? usuario.CasalInfo?.NomeCompletoPessoa1 ?? "" : usuario.CasalInfo?.NomeCompletoPessoa2 ?? "";
                    
                    if (!string.IsNullOrEmpty(emailParceiro))
                    {
                        await _emailService.EnviarNotificacaoParceiroAsync(
                            emailParceiro,
                            nomeLogado, // O nome de quem fez a ação
                            tituloPush,
                            mensagem,
                            item);
                        
                        _cache.Set(cacheKey, true, TimeSpan.FromMinutes(30));
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Falha ao enviar notificação (background). Item: {Nome}", itemNome);
            }
        }

        private static bool EhVideoRelevante(string? videoTitle, string? productName)
        {
            if (string.IsNullOrWhiteSpace(videoTitle) || string.IsNullOrWhiteSpace(productName))
                return false;

            var normTitle = NormalizarTexto(videoTitle);
            var normProduct = NormalizarTexto(productName);

            if (normTitle.Contains(normProduct) || normProduct.Contains(normTitle))
                return true;

            var stopwords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "com", "para", "sem", "de", "da", "do", "das", "dos", "em", "um", "uma", "uns", "umas",
                "kit", "conjunto", "jogo", "pecas", "peca", "modelo", "tipo", "e", "ou", "a", "o", "as", "os",
                "por", "sobre", "novo", "nova", "unidade", "unidades", "ref", "cod"
            };

            var titleWords = new HashSet<string>(normTitle.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
            var productWords = normProduct.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(w => w.Length >= 3 && !stopwords.Contains(w))
                .ToList();

            if (productWords.Count == 0) return false;

            int matches = productWords.Count(pw => titleWords.Contains(pw) || normTitle.Contains(pw));

            return productWords.Count <= 2 ? matches >= 1 : matches >= 2;
        }

        private static string NormalizarTexto(string text)
        {
            var normalized = text.Normalize(System.Text.NormalizationForm.FormD);
            var sb = new System.Text.StringBuilder();
            foreach (var c in normalized)
            {
                var uc = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c);
                if (uc != System.Globalization.UnicodeCategory.NonSpacingMark)
                {
                    if (char.IsLetterOrDigit(c) || char.IsWhiteSpace(c))
                        sb.Append(char.ToLowerInvariant(c));
                    else
                        sb.Append(' ');
                }
            }
            return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        }
    }
}
