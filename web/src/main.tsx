import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import '@fontsource/roboto/400.css';
import '@fontsource/roboto/500.css';
import '@fontsource/roboto/700.css';
import './styles/theme.css';
import './styles/app.css';
import { App } from './App';
import { initTheme } from './lib/theme';
import { installErrorReporting } from './lib/errorReport';
import { ErrorBoundary } from './components/ErrorBoundary';

initTheme();
installErrorReporting();

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <ErrorBoundary>
      <App />
    </ErrorBoundary>
  </StrictMode>,
);
