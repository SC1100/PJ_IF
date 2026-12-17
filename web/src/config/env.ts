export interface AppEnvConfig {
  apiBaseUrl: string;
  defaultSheetOpen: boolean;
}

function parseBool(value: string | undefined, fallback: boolean): boolean {
  if (value === undefined || value === '') return fallback;
  return value.toLowerCase() === 'true';
}

export const appEnv: AppEnvConfig = {
  apiBaseUrl: (import.meta.env.VITE_API_BASE_URL ?? '').replace(/\/+$/, ''),
  defaultSheetOpen: parseBool(import.meta.env.VITE_DEFAULT_SHEET_OPEN, false),
};
