import { createFileRoute, useNavigate } from "@tanstack/react-router";
import { useEffect, useState, useMemo } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import {
  Trash2,
  KeyRound,
  Target,
  Save,
  Share2,
  Copy,
  Check,
  LogOut,
  Download,
  Bell,
  BellOff,
  ExternalLink,
  Calendar,
} from "lucide-react";
import { usePwa } from "@/hooks/use-pwa";
import { useAuth } from "@/lib/auth-context";

import { usuarioService } from "@/services/usuario";
import { resumoService } from "@/services/resumo";
import { recuperarSenhaService } from "@/services/recuperar-senha";
import { itensService } from "@/services/itens";
import { Button } from "@/components/ui/button";
import { Switch } from "@/components/ui/switch";
import { Input } from "@/components/ui/input";
import { CurrencyInput } from "@/components/ui/currency-input";
import { Label } from "@/components/ui/label";
import { WidgetDiaMudanca } from "@/components/planejamento/WidgetDiaMudanca";
import { Tabs, TabsList, TabsTrigger, TabsContent } from "@/components/ui/tabs";
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
  AlertDialogTrigger,
} from "@/components/ui/alert-dialog";
import { maskDate, brToIsoDate, formatDate, brl } from "@/lib/formatters";
import { motion, type Variants } from "framer-motion";
import { PerfilSkeleton } from "@/components/ui/LoadingSkeletons";
import { cn } from "@/lib/utils";

function extrairIniciais(nome?: string | null, fallback = "U"): string {
  if (!nome || !nome.trim()) return fallback;
  const partes = nome.trim().split(/\s+/).filter(Boolean);
  if (partes.length === 0) return fallback;
  if (partes.length === 1) return partes[0].charAt(0).toUpperCase();
  return (partes[0].charAt(0) + partes[partes.length - 1].charAt(0)).toUpperCase();
}

export const Route = createFileRoute("/_authenticated/perfil")({
  head: () => ({
    meta: [{ title: "CasalPlanner | Minha conta" }, { name: "robots", content: "noindex" }],
  }),
  component: PerfilPage,
});

const containerVariants: Variants = {
  hidden: { opacity: 0 },
  show: {
    opacity: 1,
    transition: {
      staggerChildren: 0.08,
      delayChildren: 0.05,
    },
  },
};

const itemVariants: Variants = {
  hidden: { opacity: 0, y: 16 },
  show: {
    opacity: 1,
    y: 0,
    transition: {
      duration: 0.4,
      ease: [0.16, 1, 0.3, 1],
    },
  },
};

function PerfilPage() {
  const { usuario, refresh, logout, loading } = useAuth();
  const { installPrompt, triggerInstall } = usePwa();
  const navigate = useNavigate();

  const isCasal = usuario?.tipoConta === "Casal";

  if (loading || !usuario) {
    return <PerfilSkeleton />;
  }

  return (
    <motion.div
      className="w-full space-y-6 pb-12 font-sans"
      variants={containerVariants}
      initial="hidden"
      animate="show"
    >
      {/* Header matching Page 7 */}
      <motion.header
        variants={itemVariants}
        className="flex flex-col sm:flex-row sm:items-end justify-between gap-4"
      >
        <div>
          <span className="text-xs md:text-sm font-bold text-muted-foreground block mb-1">
            {isCasal ? (
              <span>
                Conta de casal • Conectado como{" "}
                <span className="text-primary font-extrabold">
                  {usuario.pessoaLogada === 2
                    ? usuario.casalInfo?.pessoa2.nome?.split(" ")[0] || "Pessoa 2"
                    : usuario.casalInfo?.pessoa1.nome?.split(" ")[0] || "Pessoa 1"}
                </span>
              </span>
            ) : (
              "Conta individual"
            )}
          </span>
          <h1 className="font-display text-2xl md:text-3xl font-bold tracking-tight text-foreground">
            Minha conta
          </h1>
        </div>

        {installPrompt && (
          <Button
            variant="outline"
            size="sm"
            onClick={triggerInstall}
            className="btn-sticker self-start sm:self-auto"
          >
            <Download className="h-4 w-4 mr-1.5" /> Instalar App
          </Button>
        )}
      </motion.header>

      {/* Main Grid: 2 columns matching Page 7 */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-6 items-start">
        {/* Left Column: Perfil, Segurança, Meta */}
        <div className="lg:col-span-7 space-y-6">
          {/* Card: Perfil */}
          <motion.div variants={itemVariants} className="card-sticker p-5 md:p-6 bg-card space-y-5">
            {isCasal ? (
              <Tabs defaultValue={usuario.pessoaLogada === 2 ? "p2" : "p1"} className="w-full">
                <TabsList className="grid grid-cols-2 mb-5 h-11 p-1 bg-muted/60 rounded-xl border border-border/60">
                  <TabsTrigger
                    value="p1"
                    className="flex items-center justify-center gap-2 h-9 rounded-lg text-xs sm:text-sm font-bold data-[state=active]:bg-card data-[state=active]:text-foreground data-[state=active]:shadow-xs transition-all"
                  >
                    <span className="h-5 w-5 rounded-full bg-p1 text-p1-foreground text-[10px] font-bold grid place-items-center shrink-0">
                      {extrairIniciais(usuario.casalInfo?.pessoa1.nome, "1")}
                    </span>
                    <span className="truncate">
                      {usuario.casalInfo?.pessoa1.nome ?? "Pessoa 1"}
                    </span>
                  </TabsTrigger>
                  <TabsTrigger
                    value="p2"
                    className="flex items-center justify-center gap-2 h-9 rounded-lg text-xs sm:text-sm font-bold data-[state=active]:bg-card data-[state=active]:text-foreground data-[state=active]:shadow-xs transition-all"
                  >
                    <span className="h-5 w-5 rounded-full bg-p2 text-p2-foreground text-[10px] font-bold grid place-items-center shrink-0">
                      {extrairIniciais(usuario.casalInfo?.pessoa2.nome, "2")}
                    </span>
                    <span className="truncate">
                      {usuario.casalInfo?.pessoa2.nome ?? "Pessoa 2"}
                    </span>
                  </TabsTrigger>
                </TabsList>
                <TabsContent value="p1" className="mt-0">
                  <PessoaForm
                    key="p1"
                    dados={{
                      nome: usuario.casalInfo?.pessoa1.nome ?? "",
                      email: usuario.casalInfo?.pessoa1.email ?? "",
                      dataNascimento: usuario.casalInfo?.pessoa1.dataNascimento ?? "",
                      receberNotificacoes: usuario.casalInfo?.pessoa1.receberNotificacoes ?? true,
                    }}
                    iniciais={extrairIniciais(usuario.casalInfo?.pessoa1.nome, "1")}
                    avatarColor="bg-p1 text-p1-foreground"
                    bloquearEmailCpf
                    somenteLeitura={usuario.pessoaLogada !== 1}
                    onSave={async (dto) => {
                      await usuarioService.atualizarPerfilCasal(usuario.id, 1, {
                        nome: dto.nome,
                        dataNascimento: dto.dataNascimento ?? null,
                        removerDataNascimento: !dto.dataNascimento,
                      });
                      await usuarioService.atualizarNotificacoes(
                        dto.receberNotificacoes ?? true,
                        1,
                      );
                      await refresh();
                    }}
                  />
                </TabsContent>
                <TabsContent value="p2" className="mt-0">
                  <PessoaForm
                    key="p2"
                    dados={{
                      nome: usuario.casalInfo?.pessoa2.nome ?? "",
                      email: usuario.casalInfo?.pessoa2.email ?? "",
                      dataNascimento: usuario.casalInfo?.pessoa2.dataNascimento ?? "",
                      receberNotificacoes: usuario.casalInfo?.pessoa2.receberNotificacoes ?? true,
                    }}
                    iniciais={extrairIniciais(usuario.casalInfo?.pessoa2.nome, "2")}
                    avatarColor="bg-p2 text-p2-foreground"
                    bloquearEmailCpf
                    somenteLeitura={usuario.pessoaLogada !== 2}
                    onSave={async (dto) => {
                      await usuarioService.atualizarPerfilCasal(usuario.id, 2, {
                        nome: dto.nome,
                        dataNascimento: dto.dataNascimento ?? null,
                        removerDataNascimento: !dto.dataNascimento,
                      });
                      await usuarioService.atualizarNotificacoes(
                        dto.receberNotificacoes ?? true,
                        2,
                      );
                      await refresh();
                    }}
                  />
                </TabsContent>
              </Tabs>
            ) : (
              <PessoaForm
                dados={{
                  nome: usuario.nomeCompleto ?? "",
                  email: usuario.email ?? "",
                  dataNascimento: usuario.dataNascimento ?? "",
                  receberNotificacoes: usuario.receberNotificacoes ?? true,
                }}
                iniciais={extrairIniciais(usuario.nomeCompleto, "U")}
                avatarColor="bg-primary text-primary-foreground"
                bloquearEmailCpf
                onSave={async (dto) => {
                  await usuarioService.atualizarPerfil({
                    nomeCompleto: dto.nome,
                    email: dto.email,
                    dataNascimento: dto.dataNascimento ?? undefined,
                    removerDataNascimento: !dto.dataNascimento,
                  });
                  await usuarioService.atualizarNotificacoes(dto.receberNotificacoes ?? true);
                  await refresh();
                }}
              />
            )}
          </motion.div>

          {/* Card: Segurança matching Page 7 */}
          <motion.div variants={itemVariants} className="card-sticker p-5 md:p-6 bg-card space-y-4">
            <h2 className="font-display font-bold text-xl text-foreground">Segurança</h2>
            <p className="text-sm font-semibold text-muted-foreground">
              Troque a senha de acesso sempre que precisar.
            </p>
            <TrocarSenhaCard />
          </motion.div>

          {/* Card: Meta Financeira Global */}
          <motion.div variants={itemVariants} className="card-sticker p-5 md:p-6 bg-card space-y-4">
            <div className="flex items-center gap-2">
              <Target className="h-5 w-5 text-primary" />
              <h2 className="font-display font-bold text-xl text-foreground">
                Meta do orçamento da casa
              </h2>
            </div>
            <p className="text-sm font-semibold text-muted-foreground">
              Defina o valor limite que vocês planejam gastar com a casa nova.
            </p>
            <MetaEnxovalCard metaUsuario={usuario.metaGlobalEnxoval ?? null} onSaved={refresh} />
          </motion.div>
        </div>

        {/* Right Column: Dia da Mudança, Lista Pública, Exportar, Sessão e Dados */}
        <div className="lg:col-span-5 space-y-6">
          {/* Card: Dia da Mudança */}
          <motion.div variants={itemVariants}>
            <WidgetDiaMudanca />
          </motion.div>

          {/* Card: Lista Pública */}
          <motion.div variants={itemVariants}>
            <ListaPublicaCard />
          </motion.div>

          {/* Card: Exportar Planejamento */}
          <motion.div variants={itemVariants}>
            <ExportarCard />
          </motion.div>

          {/* Card: Sessão e dados matching Page 7 */}
          <motion.div variants={itemVariants} className="card-sticker p-5 md:p-6 bg-card space-y-4">
            <h2 className="font-display font-bold text-xl text-foreground">Sessão e dados</h2>
            <p className="text-sm font-semibold text-muted-foreground">
              Sair deste aparelho ou limpar os dados salvos no navegador.
            </p>

            <div className="flex flex-wrap gap-3">
              <Button
                variant="outline"
                onClick={logout}
                className="btn-sticker text-muted-foreground hover:text-foreground"
              >
                <LogOut className="h-4 w-4 mr-1.5" /> Sair
              </Button>

              <AlertDialog>
                <AlertDialogTrigger asChild>
                  <Button
                    variant="outline"
                    className="btn-sticker text-destructive border-destructive/40 hover:bg-destructive/10"
                  >
                    <Trash2 className="h-4 w-4 mr-1.5" /> Excluir conta
                  </Button>
                </AlertDialogTrigger>
                <AlertDialogContent>
                  <AlertDialogHeader>
                    <AlertDialogTitle>Excluir conta permanentemente?</AlertDialogTitle>
                    <AlertDialogDescription>
                      Todos os cômodos, itens, metas e configurações serão apagados. Essa ação não
                      pode ser desfeita.
                    </AlertDialogDescription>
                  </AlertDialogHeader>
                  <AlertDialogFooter>
                    <AlertDialogCancel>Cancelar</AlertDialogCancel>
                    <AlertDialogAction
                      className="bg-destructive text-destructive-foreground hover:bg-destructive/90"
                      onClick={async () => {
                        try {
                          await usuarioService.excluirConta(usuario.id);
                          toast.success("Conta excluída com sucesso.");
                          await navigate({ to: "/", replace: true });
                          logout();
                        } catch (e) {
                          toast.error(e instanceof Error ? e.message : "Erro ao excluir conta");
                        }
                      }}
                    >
                      Excluir agora
                    </AlertDialogAction>
                  </AlertDialogFooter>
                </AlertDialogContent>
              </AlertDialog>
            </div>
          </motion.div>
        </div>
      </div>
    </motion.div>
  );
}

interface PessoaDados {
  nome: string;
  email: string;
  dataNascimento?: string | null;
  receberNotificacoes?: boolean;
}

function PessoaForm({
  dados,
  onSave,
  iniciais,
  avatarColor,
  bloquearEmailCpf = false,
  somenteLeitura = false,
}: {
  dados: PessoaDados;
  onSave: (dto: PessoaDados) => Promise<void>;
  iniciais: string;
  avatarColor: string;
  bloquearEmailCpf?: boolean;
  somenteLeitura?: boolean;
}) {
  const normalizarNasc = (raw?: string | null) => {
    if (!raw) return "";
    const formatted = formatDate(raw);
    const year = parseInt(formatted.slice(-4), 10);
    return !Number.isFinite(year) || year < 1900 ? "" : formatted;
  };

  const [nome, setNome] = useState(dados.nome ?? "");
  const [email, setEmail] = useState(dados.email ?? "");
  const [nasc, setNasc] = useState(() => normalizarNasc(dados.dataNascimento));
  const [notif, setNotif] = useState(dados.receberNotificacoes ?? true);

  const iniciaisExibicao = useMemo(() => extrairIniciais(nome, iniciais || "U"), [nome, iniciais]);

  useEffect(() => {
    setNome(dados.nome ?? "");
    setEmail(dados.email ?? "");
    setNasc(normalizarNasc(dados.dataNascimento));
    setNotif(dados.receberNotificacoes ?? true);
  }, [dados.nome, dados.email, dados.dataNascimento, dados.receberNotificacoes]);

  const mut = useMutation({
    mutationFn: async () => {
      if (nome.trim().length < 3) {
        throw new Error("O nome deve ter pelo menos 3 caracteres.");
      }
      let dataFormatada: string | null = null;
      if (nasc.trim() !== "") {
        dataFormatada = brToIsoDate(nasc);
        if (!dataFormatada) {
          throw new Error("A data de nascimento é inválida.");
        }
      }
      await onSave({
        nome: nome.trim(),
        email,
        dataNascimento: dataFormatada,
        receberNotificacoes: notif,
      });
    },
    onSuccess: () => toast.success("Dados atualizados"),
    onError: (e) => toast.error(e instanceof Error ? e.message : "Erro"),
  });

  return (
    <form
      className="space-y-4"
      onSubmit={(e) => {
        e.preventDefault();
        mut.mutate();
      }}
    >
      {/* Top Avatar + Name Summary matching Page 7 */}
      <div className="flex items-center gap-3.5 pb-2">
        <div className="relative shrink-0">
          <div
            className={cn(
              "h-12 w-12 rounded-full border-2 border-border grid place-items-center font-display font-bold text-base shadow-xs select-none",
              avatarColor,
            )}
          >
            {iniciaisExibicao}
          </div>
          {!somenteLeitura && (
            <span
              className="absolute -bottom-0.5 -right-0.5 h-3.5 w-3.5 rounded-full bg-emerald-500 border-2 border-card"
              title="Perfil conectado no momento"
            />
          )}
        </div>
        <div className="min-w-0">
          <div className="flex items-center gap-2 flex-wrap">
            <span className="font-display font-bold text-lg text-foreground block truncate">
              {nome || "Seu nome"}
            </span>
            {!somenteLeitura ? (
              <span className="text-[10px] font-bold px-2 py-0.5 rounded-full bg-emerald-500/15 text-emerald-600 dark:text-emerald-400 border border-emerald-500/30 shrink-0">
                Conectado agora (Você)
              </span>
            ) : (
              <span className="text-[10px] font-bold px-2 py-0.5 rounded-full bg-muted text-muted-foreground border border-border shrink-0">
                Parceiro(a)
              </span>
            )}
          </div>
          <span className="text-xs font-semibold text-muted-foreground block truncate">
            {email || "[e-mail]"}
          </span>
        </div>
      </div>

      <div className="space-y-3">
        <div className="space-y-1">
          <Label className="text-xs font-bold text-foreground">Nome completo</Label>
          <Input
            value={nome}
            onChange={(e) => setNome(e.target.value)}
            required
            disabled={somenteLeitura}
            placeholder="Nome completo"
          />
        </div>

        <div className="space-y-1">
          <Label className="text-xs font-bold text-foreground">E-mail</Label>
          <Input
            type="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            required
            disabled={bloquearEmailCpf || somenteLeitura}
            readOnly={bloquearEmailCpf || somenteLeitura}
            placeholder="seu@email.com"
          />
        </div>

        <div className="space-y-1">
          <Label className="text-xs font-bold text-foreground">Data de nascimento</Label>
          <Input
            value={nasc}
            onChange={(e) => setNasc(maskDate(e.target.value))}
            placeholder="dd/mm/aaaa"
            disabled={somenteLeitura}
          />
        </div>

        <div className="flex items-center justify-between pt-2">
          <div className="flex flex-col">
            <Label className="text-xs font-bold text-foreground flex items-center gap-1.5">
              {notif ? (
                <Bell className="h-3.5 w-3.5 text-primary" />
              ) : (
                <BellOff className="h-3.5 w-3.5 text-muted-foreground" />
              )}
              Receber Notificações
            </Label>
            <span className="text-[11px] font-semibold text-muted-foreground">
              Avisos sobre compras e alterações feitas na casa.
            </span>
          </div>
          <Switch checked={notif} onCheckedChange={setNotif} disabled={somenteLeitura} />
        </div>
      </div>

      {!somenteLeitura && (
        <div className="pt-2">
          <Button
            type="submit"
            disabled={mut.isPending}
            className="btn-sticker bg-primary text-primary-foreground hover:bg-primary/95"
          >
            <Save className="h-4 w-4 mr-1.5" />
            {mut.isPending ? "Salvando..." : "Salvar alterações"}
          </Button>
        </div>
      )}
    </form>
  );
}

function MetaEnxovalCard({
  metaUsuario,
  onSaved,
}: {
  metaUsuario: number | null;
  onSaved: () => Promise<void> | void;
}) {
  const qc = useQueryClient();
  const { isAuthenticated } = useAuth();
  const resumoQ = useQuery({
    queryKey: ["resumo-meta"],
    queryFn: () => resumoService.obterRaw(),
    enabled: typeof window !== "undefined" && isAuthenticated,
  });
  const metaResumo =
    (resumoQ.data as { enxoval?: { metaGlobalEnxoval?: number | null } } | undefined)?.enxoval
      ?.metaGlobalEnxoval ?? null;
  const meta = metaUsuario ?? metaResumo;
  const [valor, setValor] = useState<number>(meta != null ? Number(meta) : 0);

  useEffect(() => setValor(meta != null ? Number(meta) : 0), [meta]);

  const mut = useMutation({
    mutationFn: () => usuarioService.atualizarMetaEnxoval(valor),
    onSuccess: async () => {
      toast.success("Meta atualizada");
      qc.invalidateQueries({ queryKey: ["resumo-meta"] });
      qc.invalidateQueries({ queryKey: ["resumo"] });
      await onSaved();
    },
    onError: (e) => toast.error(e instanceof Error ? e.message : "Erro"),
  });

  return (
    <form
      className="flex gap-2"
      onSubmit={(e) => {
        e.preventDefault();
        mut.mutate();
      }}
    >
      <CurrencyInput value={valor} onValueChange={setValor} placeholder="R$ 0,00" />
      <Button
        type="submit"
        disabled={mut.isPending}
        className="btn-sticker bg-primary text-primary-foreground hover:bg-primary/95 shrink-0"
      >
        Salvar
      </Button>
    </form>
  );
}

function TrocarSenhaCard() {
  const { usuario, logout } = useAuth();
  const navigate = useNavigate();

  const emailDaConta =
    usuario?.tipoConta === "Casal"
      ? usuario.pessoaLogada === 2
        ? (usuario.casalInfo?.pessoa2.email ?? usuario.email ?? "")
        : (usuario.casalInfo?.pessoa1.email ?? usuario.email ?? "")
      : (usuario?.email ?? "");

  const mut = useMutation({
    mutationFn: () => recuperarSenhaService.esqueciSenha(emailDaConta),
    onSuccess: async () => {
      toast.success("E-mail enviado! Verifique sua caixa de entrada.");
      await navigate({ to: "/recuperar-senha", search: { email: emailDaConta, step: 2 } });
      logout();
    },
    onError: (e) => toast.error(e instanceof Error ? e.message : "Erro ao enviar e-mail"),
  });

  return (
    <Button
      type="button"
      variant="outline"
      onClick={() => mut.mutate()}
      disabled={mut.isPending}
      className="btn-sticker"
    >
      <KeyRound className="h-4 w-4 mr-1.5" />
      {mut.isPending ? "Enviando e-mail..." : "Trocar senha"}
    </Button>
  );
}

function ListaPublicaCard() {
  const { usuario, refresh } = useAuth();
  const [ativa, setAtiva] = useState(usuario?.listaPublicaAtiva ?? false);

  useEffect(() => {
    setAtiva(usuario?.listaPublicaAtiva ?? false);
  }, [usuario]);

  const mut = useMutation({
    mutationFn: (novoStatus: boolean) => usuarioService.configurarListaPublica(novoStatus),
    onSuccess: async () => {
      toast.success("Configuração da lista pública atualizada!");
      await refresh();
    },
    onError: (e) => {
      toast.error(e instanceof Error ? e.message : "Erro ao atualizar");
      setAtiva(usuario?.listaPublicaAtiva ?? false);
    },
  });

  const link = `${typeof window !== "undefined" ? window.location.origin : ""}/lista/${usuario?.slugListaPublica || ""}`;

  const shareLink = () => {
    if (navigator.share) {
      navigator
        .share({
          title: "Nossa Lista de Desejos",
          text: "Confira nossa lista de desejos do CasalPlanner!",
          url: link,
        })
        .catch(() => {});
    } else {
      navigator.clipboard
        .writeText(link)
        .then(() => toast.success("Link copiado!"))
        .catch(() => toast.error("Não foi possível copiar o link."));
    }
  };

  return (
    <div className="card-sticker p-5 md:p-6 bg-card space-y-4">
      <div className="flex items-center justify-between gap-2">
        <div className="flex items-center gap-2">
          <Share2 className="h-5 w-5 text-primary" />
          <h2 className="font-display font-bold text-xl text-foreground">Lista pública</h2>
        </div>
        <Switch
          id="lista-ativa"
          checked={ativa}
          onCheckedChange={(val) => {
            setAtiva(val);
            mut.mutate(val);
          }}
          disabled={mut.isPending}
        />
      </div>

      <p className="text-xs font-semibold text-muted-foreground">
        Compartilhe seus itens desejados com amigos e familiares por um endereço público.
      </p>

      {usuario?.listaPublicaAtiva && usuario?.slugListaPublica && (
        <div className="space-y-3 pt-2">
          <div className="card-sticker p-2.5 bg-muted/30 flex items-center justify-between gap-2">
            <span className="text-xs font-bold text-foreground truncate">{link}</span>
            <Button
              variant="ghost"
              size="icon"
              className="h-7 w-7 shrink-0"
              onClick={() => {
                navigator.clipboard
                  .writeText(link)
                  .then(() => toast.success("Link copiado!"))
                  .catch(() => toast.error("Não foi possível copiar o link."));
              }}
            >
              <Copy className="h-3.5 w-3.5" />
            </Button>
          </div>

          <div className="grid grid-cols-2 gap-2">
            <Button variant="outline" className="btn-sticker text-xs" asChild>
              <a href={link} target="_blank" rel="noopener noreferrer">
                <ExternalLink className="h-3.5 w-3.5 mr-1.5" /> Acessar
              </a>
            </Button>
            <Button variant="outline" className="btn-sticker text-xs" onClick={shareLink}>
              <Share2 className="h-3.5 w-3.5 mr-1.5" /> Compartilhar
            </Button>
          </div>
        </div>
      )}
    </div>
  );
}

function ExportarCard() {
  const [exportando, setExportando] = useState(false);

  const handleExportarCSV = async () => {
    setExportando(true);
    try {
      const todosItens = await itensService.listar();

      const cabecalho = [
        "Item",
        "Marca",
        "Loja",
        "Quantidade",
        "Preço Unitário",
        "Total",
        "Comprado",
        "Data Compra",
        "Origem",
      ];
      const linhas = todosItens.map((it) => [
        `"${it.nome.replace(/"/g, '""')}"`,
        `"${(it.marca || "").replace(/"/g, '""')}"`,
        `"${(it.loja || "").replace(/"/g, '""')}"`,
        it.quantidade,
        it.preco.toString().replace(".", ","),
        (it.preco * it.quantidade).toString().replace(".", ","),
        it.comprado ? (it.origem === "ganho" ? "Ganhado" : "Sim") : "Não",
        it.dataCompra ? formatDate(it.dataCompra) : "",
        it.origem ?? "",
      ]);

      const conteudoCSV = [cabecalho.join(";"), ...linhas.map((l) => l.join(";"))].join("\n");
      const blob = new Blob(["\uFEFF" + conteudoCSV], { type: "text/csv;charset=utf-8;" });
      const url = URL.createObjectURL(blob);
      const link = document.createElement("a");
      link.href = url;
      link.setAttribute(
        "download",
        `Planejamento_CasalPlanner_${new Date().toISOString().split("T")[0]}.csv`,
      );
      document.body.appendChild(link);
      link.click();
      document.body.removeChild(link);
      setTimeout(() => URL.revokeObjectURL(url), 1000);
      toast.success("CSV exportado!");
    } catch {
      toast.error("Erro ao exportar CSV");
    } finally {
      setExportando(false);
    }
  };

  const handleExportarPDF = async () => {
    setExportando(true);
    try {
      const [{ default: jsPDF }, { default: autoTable }] = await Promise.all([
        import("jspdf"),
        import("jspdf-autotable"),
      ]);
      const todosItens = await itensService.listar();

      const itensNaoComprados = todosItens.filter((it) => !it.comprado);
      const totalGasto = todosItens
        .filter((it) => !["ganho", "presente", "prometido"].includes(it.origem ?? ""))
        .reduce((s, it) => s + it.preco * it.quantidade, 0);
      const totalRestante = itensNaoComprados
        .filter((it) => !["ganho", "presente", "prometido"].includes(it.origem ?? ""))
        .reduce((s, it) => s + it.preco * it.quantidade, 0);

      const doc = new jsPDF();
      doc.setFontSize(20);
      doc.setTextColor(47, 125, 91);
      doc.text("CasalPlanner | Lista de Itens", 14, 20);

      doc.setFontSize(11);
      doc.setTextColor(36, 48, 42);
      doc.text(`Total gasto: ${brl(totalGasto)}`, 14, 30);
      doc.text(`Pendente: ${brl(totalRestante)}`, 14, 37);

      const tableData = itensNaoComprados.map((it, i) => [
        i + 1,
        it.nome,
        it.marca || "-",
        it.loja || "-",
        it.quantidade,
        brl(it.preco),
        brl(it.preco * it.quantidade),
      ]);

      autoTable(doc, {
        startY: 45,
        head: [["#", "Item", "Marca", "Loja", "Qtd", "Preço", "Total"]],
        body: tableData,
        theme: "grid",
        headStyles: {
          fillColor: [47, 125, 91],
          textColor: 255,
          fontStyle: "bold",
        },
      });

      doc.save("planejamento-casal-planner.pdf");
      toast.success("PDF gerado!");
    } catch {
      toast.error("Erro ao gerar PDF");
    } finally {
      setExportando(false);
    }
  };

  return (
    <div className="card-sticker p-5 md:p-6 bg-card space-y-4">
      <div className="flex items-center gap-2">
        <Download className="h-5 w-5 text-primary" />
        <h2 className="font-display font-bold text-xl text-foreground">Exportar dados</h2>
      </div>
      <p className="text-xs font-semibold text-muted-foreground">
        Baixe sua lista de itens em planilha ou documento PDF.
      </p>

      <div className="grid grid-cols-2 gap-2">
        <Button
          variant="outline"
          className="btn-sticker text-xs"
          onClick={handleExportarCSV}
          disabled={exportando}
        >
          CSV (Excel)
        </Button>
        <Button
          variant="outline"
          className="btn-sticker text-xs"
          onClick={handleExportarPDF}
          disabled={exportando}
        >
          PDF
        </Button>
      </div>
    </div>
  );
}
