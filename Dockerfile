FROM node:20-alpine

WORKDIR /app

# Copia package.json raiz e dos packages
COPY package.json tsconfig.base.json ./
COPY packages/shared/package.json ./packages/shared/
COPY packages/brain/package.json ./packages/brain/
COPY packages/agent/package.json ./packages/agent/

# Instala dependências
RUN npm install

# Copia código fonte
COPY packages/ ./packages/

# Build
RUN npm run build

# Expõe porta
EXPOSE 3010

# Start
CMD ["node", "packages/brain/dist/index.js"]
