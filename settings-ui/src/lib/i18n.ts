export interface TaskbarLyricsI18nApi {
  readonly language: string;
  readonly locale: string;
  t(key: string): string;
  format(key: string, ...values: unknown[]): string;
  translateDocument?(): void;
}

declare global {
  interface Window {
    taskbarLyricsI18n?: TaskbarLyricsI18nApi;
    taskbarLyricsInitialPage?: string;
    taskbarLyricsInitialUiLanguages?: unknown;
    taskbarLyricsInitialUiLanguage?: string;
    chrome?: {
      webview?: {
        postMessage(message: string): void;
      };
    };
    settingsApp?: {
      receive(envelope: unknown): void;
    };
  }
}

function getApi(): TaskbarLyricsI18nApi {
  return (
    window.taskbarLyricsI18n ?? {
      language: "Zh-CN",
      locale: "zh-CN",
      t: (key: string) => key,
      format: (key: string, ...values: unknown[]) =>
        key.replace(/\{(\d+)\}/g, (match, index) => {
          const i = Number(index);
          return i < values.length ? String(values[i] ?? "") : match;
        }),
    }
  );
}

export function t(key: string): string {
  return getApi().t(key);
}

export function formatText(key: string, ...values: unknown[]): string {
  return getApi().format(key, ...values);
}

export function getLocale(): string {
  return getApi().locale;
}

export function applyDocumentLocale(): void {
  document.documentElement.lang = getLocale();
}
