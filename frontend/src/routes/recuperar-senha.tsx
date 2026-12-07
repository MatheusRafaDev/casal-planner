import { createFileRoute, Link } from "@tanstack/react-router";
import { ArrowLeft } from "lucide-react";
import { WizardRecuperarSenha } from "@/components/auth/WizardRecuperarSenha";
import { BrandLogoText, BrandLogoIcon } from "@/components/ui/BrandLogo";
import { BRAND_CONFIG } from "@/design-system";

export const Route = createFileRoute("/recuperar-senha")({
  validateSearch: (search: Record<string, unknown>): { email?: string; step?: 1 | 2 | 3 } => {
    const rawStep = Number(search.step);
    const step: 1 | 2 | 3 = rawStep === 2 ? 2 : rawStep === 3 ? 3 : 1;
    return {
      email: typeof search.email === "string" ? search.email : undefined,
      step,
    };
  },
  head: () => ({
    meta: [
      { title: `${BRAND_CONFIG.name} | Recuperar senha` },
      { name: "robots", content: "noindex" },
    ],
  }),
  component: RecuperarPage,
});

function RecuperarPage() {
  const search = Route.useSearch();
  return (
    <div className="min-h-screen bg-background relative flex flex-col items-center justify-center selection:bg-gold/30 font-sans px-4 pt-[calc(1.5rem+env(safe-area-inset-top,0px))] pb-[calc(1.5rem+env(safe-area-inset-bottom,0px))] pl-[calc(1rem+env(safe-area-inset-left,0px))] pr-[calc(1rem+env(safe-area-inset-right,0px))]">
      <div className="card-sticker-lg w-full max-w-[420px] bg-card p-6 sm:p-10 shadow-[5px_5px_0_var(--border)]">
        <div className="flex flex-col items-center text-center space-y-4 mb-8">
          <Link to="/" className="mb-2 inline-flex items-center justify-center gap-3">
            <BrandLogoIcon size="lg" className="h-9 w-9" />
            <BrandLogoText size="lg" />
          </Link>
          <div className="space-y-2">
            <h1 className="font-display text-2xl font-bold tracking-tight text-foreground">
              Recuperar senha
            </h1>
            <p className="text-sm text-muted-foreground font-medium">
              Siga os passos abaixo para recuperar seu acesso.
            </p>
          </div>
        </div>

        <WizardRecuperarSenha initialEmail={search.email} startStep={search.step} />

        <div className="mt-8 text-center border-t-2 border-border/20 pt-6">
          <Link
            to="/login"
            className="inline-flex items-center gap-2 text-sm font-bold text-foreground/80 hover:text-foreground transition-colors"
          >
            <ArrowLeft className="h-4 w-4" /> Voltar para o login
          </Link>
        </div>
      </div>
      <div className="mt-8 text-center text-xs font-semibold text-muted-foreground">
        {BRAND_CONFIG.name} © {new Date().getFullYear()}
      </div>
    </div>
  );
}
