export const config = {
  oidcAuthority: import.meta.env.VITE_OIDC_AUTHORITY || 'http://localhost:7400/',
  natsManagerUrl: import.meta.env.VITE_NATS_MANAGER_URL || 'http://localhost:7410',
}
