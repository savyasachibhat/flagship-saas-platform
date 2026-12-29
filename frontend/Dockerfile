# Multi-stage build - node only exists to produce a static dist/ output; the final image is
# nginx serving plain files, which is all a running container actually needs (no Node runtime,
# no npm, no node_modules in the shipped image).
FROM node:22-alpine AS build
WORKDIR /app

# package*.json copied first so Docker's layer cache can skip `npm ci` on a rebuild that only
# touched source files, not dependencies.
COPY package*.json ./
RUN npm ci

COPY . .
# The "docker" configuration (angular.json) swaps in environment.docker.ts (apiBaseUrl: '') via
# fileReplacements - nginx.conf below reverse-proxies /api, /graphql, and /hangfire to the api
# container on this same origin, so every request the Angular services build is same-origin
# inside docker-compose, with no CORS configuration needed for this path.
RUN npx ng build --configuration docker

FROM nginx:1.27-alpine AS final
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist/frontend/browser /usr/share/nginx/html

EXPOSE 80
