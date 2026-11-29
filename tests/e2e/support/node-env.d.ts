// The only Node.js API the suite uses is `process.env` (configuration in playwright.config.ts).
// Declared here instead of adding `@types/node`, which is not in the approved package baseline (ADR-025).
declare const process: {
  readonly env: Readonly<Record<string, string | undefined>>;
};
