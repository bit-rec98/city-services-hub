# Build stage
FROM node:24-alpine AS builder
WORKDIR /app

# Copiar archivos de dependencias
COPY package*.json ./

# Instalar dependencias
RUN npm ci

# Copiar código fuente
COPY . .

# URL del API que usa el navegador. Por defecto es relativa: el Nginx de esta imagen reenvía /api al
# API Gateway, así que el navegador solo habla con su propio origen (sin CORS ni puertos expuestos).
ARG VITE_API_URL=/api/v1
ENV VITE_API_URL=$VITE_API_URL

# Build de producción
RUN npm run build

# Production stage con nginx
FROM nginx:alpine AS production
WORKDIR /usr/share/nginx/html

# Copiar configuración de nginx
COPY nginx.conf /etc/nginx/nginx.conf

# Copiar archivos estáticos del build
COPY --from=builder /app/dist .

# Exponer puerto
EXPOSE 80

# Comando para iniciar nginx
CMD ["nginx", "-g", "daemon off;"]
