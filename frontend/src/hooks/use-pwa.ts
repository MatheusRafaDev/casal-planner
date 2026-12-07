import { useEffect, useState } from "react";

interface BeforeInstallPromptEvent extends Event {
  prompt: () => Promise<void>;
  userChoice: Promise<{ outcome: "accepted" | "dismissed" }>;
}

interface UsePwaReturn {
  /** true quando o app está rodando como PWA instalado */
  isInstalled: boolean;
  /** evento capturado — null até o browser disparar beforeinstallprompt */
  installPrompt: BeforeInstallPromptEvent | null;
  /** dispara o prompt nativo de instalação */
  triggerInstall: () => Promise<"accepted" | "dismissed" | null>;
}

let sharedInstallPrompt: BeforeInstallPromptEvent | null = null;
const promptListeners = new Set<(e: BeforeInstallPromptEvent | null) => void>();
let pwaListenersBound = false;

function ensureGlobalPwaListeners() {
  if (typeof window === "undefined" || pwaListenersBound) return;
  pwaListenersBound = true;

  window.addEventListener("beforeinstallprompt", (e: Event) => {
    e.preventDefault();
    sharedInstallPrompt = e as BeforeInstallPromptEvent;
    promptListeners.forEach((fn) => fn(sharedInstallPrompt));
  });

  window.addEventListener("appinstalled", () => {
    sharedInstallPrompt = null;
    promptListeners.forEach((fn) => fn(null));
  });
}

export function usePwa(): UsePwaReturn {
  const [isInstalled, setIsInstalled] = useState(false);
  const [installPrompt, setInstallPrompt] = useState<BeforeInstallPromptEvent | null>(
    () => sharedInstallPrompt,
  );

  useEffect(() => {
    ensureGlobalPwaListeners();

    const mql = window.matchMedia("(display-mode: standalone)");
    setIsInstalled(mql.matches || (navigator as { standalone?: boolean }).standalone === true);
    const handleChange = (e: MediaQueryListEvent) => setIsInstalled(e.matches);
    mql.addEventListener("change", handleChange);

    const onPromptChange = (promptEvent: BeforeInstallPromptEvent | null) => {
      setInstallPrompt(promptEvent);
      if (promptEvent === null && mql.matches) {
        setIsInstalled(true);
      }
    };
    promptListeners.add(onPromptChange);
    setInstallPrompt(sharedInstallPrompt);

    return () => {
      mql.removeEventListener("change", handleChange);
      promptListeners.delete(onPromptChange);
    };
  }, []);

  const triggerInstall = async (): Promise<"accepted" | "dismissed" | null> => {
    const prompt = installPrompt ?? sharedInstallPrompt;
    if (!prompt) return null;
    await prompt.prompt();
    const { outcome } = await prompt.userChoice;
    if (outcome === "accepted") {
      sharedInstallPrompt = null;
      promptListeners.forEach((fn) => fn(null));
    }
    return outcome;
  };

  return { isInstalled, installPrompt, triggerInstall };
}
