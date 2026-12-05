/**
 * Frontend configuration. Only public, non-secret values belong here: no tokens, keys or passwords.
 * In development the Angular dev server proxies `apiBaseUrl` to the .NET API (see proxy.conf.json).
 */
export const environment = {
  appName: 'SocialSphere AI',
  /** Base path for every backend call. Change this one value to point the app at another API host. */
  apiBaseUrl: '/api',
  /** Base path for images the API serves from local storage. */
  mediaBaseUrl: '',
};
