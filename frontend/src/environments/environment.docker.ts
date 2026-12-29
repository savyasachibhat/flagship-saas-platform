export const environment = {
  production: true,
  // Empty, not a host - nginx (see frontend/nginx.conf) reverse-proxies /api, /graphql, and
  // /hangfire to the api container on the same origin the frontend is served from, so every
  // request the services build (`${environment.apiBaseUrl}/api/...`) is already same-origin
  // inside docker-compose. No CORS configuration needed for this path at all - unlike the
  // Angular dev server (localhost:4200) talking to `dotnet run` (localhost:5280), which is
  // genuinely cross-origin (see bug #13).
  apiBaseUrl: '',
};
