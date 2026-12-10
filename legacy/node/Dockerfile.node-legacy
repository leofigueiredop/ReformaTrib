FROM node:20-alpine

WORKDIR /app

# Copia package.json raiz e dos packages
COPY package.json tsconfig.base.json ./
COPY packages/shared/package.json ./packages/shared/
COPY packages/brain/package.json ./packages/brain/
COPY packages/agent/package.json ./packages/agent/

# Instala dependências (inclui devDependencies para build)
RUN npm ci || npm install

# Copia código fonte
COPY packages/ ./packages/

# Build
RUN npm run build

# Remove devDependencies após build
RUN npm prune --omit=dev

# Expõe porta
EXPOSE 3010

# Health check
HEALTHCHECK --interval=30s --timeout=10s --start-period=5s --retries=3 \
  CMD node -e "require('http').get('http://localhost:3010/api/status', (r) => {process.exit(r.statusCode === 200 ? 0 : 1)})"

# Start
CMD ["node", "packages/brain/dist/index.js"]
