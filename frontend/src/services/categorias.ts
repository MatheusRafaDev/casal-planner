import { api } from "@/lib/api";
import type { Categoria } from "./types";

export interface CategoriaInputDTO {
  nome: string;
  icon: string;
  bg: string;
  ordem?: number;
  metaOrcamento?: number | null;
  removerMeta?: boolean;
}

export const categoriasService = {
  listar: () => api<Categoria[]>("/api/categorias"),
  criar: (dto: CategoriaInputDTO) =>
    api<Categoria>("/api/categorias", { method: "POST", body: dto }),
  atualizar: async (id: string, dto: Partial<CategoriaInputDTO>): Promise<Categoria> => {
    const res = await api<Categoria | { categoria: Categoria }>(`/api/categorias/${id}`, {
      method: "PUT",
      body: dto,
    });
    return "categoria" in res ? res.categoria : res;
  },
  excluir: (id: string) => api(`/api/categorias/${id}`, { method: "DELETE" }),
};
