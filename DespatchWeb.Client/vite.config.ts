import {defineConfig, type TestProjectInlineConfiguration} from 'vitest/config';
import react from '@vitejs/plugin-react';
import {VitePWA} from 'vite-plugin-pwa';
import {fileURLToPath} from 'node:url';

// Dev-only: the .NET host that serves the API and MVC endpoints (see Properties/launchSettings.json).
const hostTarget = process.env.DESPATCH_HOST_URL ?? 'http://despatch.local.deliverdifferent.com:63277';

// Every controller route prefix the SPA calls. Anchored with a trailing slash so bare client routes
// (/overview, /settings) are never swallowed by the proxy. ASP.NET routing is case-insensitive and the
// client calls lower-case routes (config/, courier/, job/), so the match must be too.
const controllerPrefixes = [
    'AccessorialCharge', 'AddressAutocomplete', 'Ai', 'Config', 'Context', 'Courier', 'DispatchLayout',
    'JobChangeRequest', 'Job', 'Messages', 'NationwideJob', 'Note', 'Overview', 'StaffPreference',
    'Task', 'TenantSettings', 'Account', 'Home',
];
const anyCase = (word: string) => word.replace(/[a-z]/gi, c => `[${c.toLowerCase()}${c.toUpperCase()}]`);
const proxied = {target: hostTarget, changeOrigin: false};

const testMock = (file: string) => fileURLToPath(new URL(`./src/test/mocks/${file}`, import.meta.url));

const nodeModule = (names: string) => new RegExp(`[\\\\/]node_modules[\\\\/](${names})[\\\\/]`);

const testProjects: TestProjectInlineConfiguration[] = [
    {
        extends: true,
        // These ESM packages are stubbed in unit tests; the integration suite renders the real ones.
        resolve: {
            alias: {
                'virtual:pwa-register/react': testMock('pwaRegisterMock.ts'),
                'react-markdown': testMock('reactMarkdownMock.tsx'),
                'remark-gfm': testMock('remarkGfmMock.ts'),
                'react-resizable-panels': testMock('reactResizablePanelsMock.tsx'),
            },
        },
        test: {
            name: 'unit',
            // Reuses one jsdom per worker while keeping a fresh module context per file; ~2x faster than forks here.
            pool: 'vmThreads',
            include: ['src/**/*.{spec,test}.{ts,tsx}'],
            exclude: ['**/node_modules/**', '**/__integration__/**'],
            setupFiles: ['src/test/setup.ts', 'src/test/noNetwork.ts'],
        },
    },
    {
        extends: true,
        resolve: {alias: {'virtual:pwa-register/react': testMock('pwaRegisterMock.ts')}},
        test: {
            name: 'integration',
            include: ['src/**/__integration__/**/*.test.{ts,tsx}'],
            setupFiles: ['src/test/setup.ts', 'src/test/utils/msw/setupIntegration.ts'],
        },
    },
];

// https://vite.dev/config/
export default defineConfig(({command}) => ({
    // The host serves the built SPA from /dist; the dev server runs at the root so client routes match.
    base: command === 'build' ? '/dist/' : '/',
    plugins: [
        react(),
        // App-shell precache only. The SW lives under /dist but the host sends Service-Worker-Allowed: /, so it
        // controls the whole origin; the denylist keeps API, health and controller routes on the network.
        VitePWA({
            registerType: 'prompt',
            manifest: false,
            scope: '/',
            workbox: {
                navigateFallback: 'index.html',
                navigateFallbackDenylist: [
                    /^\/api\//i, /^\/dist\//i, /^\/health/i,
                    new RegExp(`^/(${controllerPrefixes.map(anyCase).join('|')})(/|$)`),
                ],
                cleanupOutdatedCaches: true,
                maximumFileSizeToCacheInBytes: 4 * 1024 * 1024,
            },
        }),
    ],
    // Swapped for a per-request nonce by MapSpaFallback; the built index.html must never be cached or served statically.
    html: {cspNonce: '__CSP_NONCE__'},
    build: {
        outDir: '../wwwroot/dist',
        emptyOutDir: true,
        chunkSizeWarningLimit: 600,
        rolldownOptions: {
            output: {
                codeSplitting: {
                    groups: [
                        {name: 'vendor-react', test: nodeModule('react|react-dom|react-router|scheduler'), priority: 50},
                        {
                            name: 'vendor-mantine',
                            test: nodeModule('@mantine|@floating-ui|react-remove-scroll|react-remove-scroll-bar|react-style-singleton|use-callback-ref|use-sidecar|react-textarea-autosize|react-number-format|@deliver-different|clsx|tslib'),
                            priority: 40,
                        },
                        {name: 'vendor-query', test: nodeModule('@tanstack|axios'), priority: 30},
                        {name: 'vendor-icons', test: nodeModule('@tabler|lucide-react'), priority: 30},
                        {name: 'vendor-dayjs', test: nodeModule('dayjs|windows-iana'), priority: 30},
                        {
                            name: 'vendor-markdown',
                            test: nodeModule('react-markdown|remark-.*|micromark.*|unified|unist-.*|mdast-.*|hast-.*|vfile|vfile-.*|bail|trough|decode-named-character-reference|character-entities.*|trim-lines|html-url-attributes|space-separated-tokens|comma-separated-tokens|property-information|estree-.*|ccount|escape-string-regexp|devlop|longest-streak|markdown-table|zwitch'),
                            priority: 20,
                        },
                    ],
                },
            },
        },
    },
    server: {
        host: true,
        port: 5174,
        strictPort: true,
        allowedHosts: ['despatch.local.deliverdifferent.com'],
        proxy: {
            '/api': proxied,
            [`^/(${controllerPrefixes.map(anyCase).join('|')})/`]: proxied,
            '^/(images/|favicon\\.(svg|ico)|dispmain\\.ico|health)': proxied,
        },
    },
    test: {
        globals: true,
        environment: 'jsdom',
        clearMocks: true,
        testTimeout: 30000,
        hookTimeout: 30000,
        coverage: {
            provider: 'v8',
            include: ['src/**/*.{ts,tsx}'],
            exclude: ['src/**/*.d.ts', 'src/test/**'],
            reporter: ['text', 'lcov', 'cobertura'],
            thresholds: {branches: 10, functions: 10, lines: 15, statements: 15},
        },
        projects: testProjects,
    },
}));
