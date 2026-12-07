import { api } from "@/lib/api";
import type { LoginResponse, Usuario } from "./types";

export interface RegistroIndividualDTO {
  nomeCompleto: string;
  email: string;
  senha: string;
  dataNascimento?: string;
  metaGlobalEnxoval?: number;
}

export interface RegistroCasalDTO {
  pessoa1: {
    nome: string;
    email: string;
    senha: string;
    dataNascimento?: string;
  };
  pessoa2: {
    nome: string;
    email: string;
    senha: string;
    dataNascimento?: string;
  };
  metaGlobalEnxoval?: number;
}

export const usuarioService = {
  registrarIndividual: (dto: RegistroIndividualDTO) =>
    api<LoginResponse>("/api/usuario/registrar", {
      method: "POST",
      body: dto,
    }),
  registrarCasal: (dto: RegistroCasalDTO) =>
    api<LoginResponse>("/api/usuario/registrar-casal", {
      method: "POST",
      body: {
        nomeCompletoPessoa1: dto.pessoa1.nome,
        emailPessoa1: dto.pessoa1.email,
        senhaPessoa1: dto.pessoa1.senha,
        dataNascimentoPessoa1: dto.pessoa1.dataNascimento,
        nomeCompletoPessoa2: dto.pessoa2.nome,
        emailPessoa2: dto.pessoa2.email,
        senhaPessoa2: dto.pessoa2.senha,
        dataNascimentoPessoa2: dto.pessoa2.dataNascimento,
        metaGlobalEnxoval: dto.metaGlobalEnxoval,
      },
    }),
  atualizarPerfil: (dto: Partial<Usuario> & { removerDataNascimento?: boolean }) =>
    api<Usuario>("/api/usuario/perfil", { method: "PUT", body: dto }),
  atualizarPerfilCasal: (
    id: string,
    pessoa: 1 | 2,
    dto: { nome?: string; dataNascimento?: string | null; removerDataNascimento?: boolean },
  ) =>
    api<Usuario>(`/api/usuario/perfil-casal/${id}`, {
      method: "PUT",
      body:
        pessoa === 2
          ? {
              nomeCompletoPessoa2: dto.nome,
              dataNascimentoPessoa2: dto.dataNascimento,
              removerDataNascimentoPessoa2: dto.removerDataNascimento ?? false,
            }
          : {
              nomeCompletoPessoa1: dto.nome,
              dataNascimentoPessoa1: dto.dataNascimento,
              removerDataNascimentoPessoa1: dto.removerDataNascimento ?? false,
            },
    }),
  toggleModoEscuro: (id: string, modoEscuro: boolean) =>
    api<Usuario>(`/api/usuario/modo-escuro/${id}`, {
      method: "PUT",
      body: { modoEscuro },
    }),
  alterarSenha: (email: string, senhaAtual: string, novaSenha: string) =>
    api("/api/usuario/alterar-senha", {
      method: "POST",
      body: { email, senhaAtual, novaSenha },
    }),
  excluirConta: (id: string) => api(`/api/usuario/usuario/${id}`, { method: "DELETE" }),
  atualizarMetaEnxoval: (meta: number) =>
    api<Usuario>("/api/usuario/perfil", {
      method: "PUT",
      body: { metaGlobalEnxoval: meta },
    }),
  atualizarNotificacoes: (receberNotificacoes: boolean, pessoaId?: number) =>
    api("/api/usuario/notificacoes", {
      method: "PUT",
      body: { receberNotificacoes, pessoaId },
    }),
  configurarListaPublica: (ativa: boolean) =>
    api<{ success: boolean; message: string; usuario: Usuario }>("/api/usuario/lista-publica", {
      method: "PUT",
      body: { ativa },
    }),
  atualizarDataMudanca: (dto: {
    dataMudanca?: string | null;
    cidadeMudanca?: string | null;
    latitudeMudanca?: number | null;
    longitudeMudanca?: number | null;
  }) =>
    api<Usuario>("/api/usuario/data-mudanca", {
      method: "PUT",
      body: dto,
    }),
};
