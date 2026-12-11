import React from 'react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render } from '@testing-library/react';

/** Renderiza una página dentro de un router en memoria y un QueryClient limpio (sin reintentos). */
export const renderPage = (ui: React.ReactElement, path = '/', routePath = '/') => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path={routePath} element={ui} />
          <Route path="*" element={<div>otra página</div>} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
};
