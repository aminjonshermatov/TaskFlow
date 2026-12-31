const target = process.env['TASKFLOW_API_URL'] || 'http://localhost:8080';

export default {
  '/otlp': {
    target,
    secure: false,
    changeOrigin: false,
  },
  '/api': {
    target,
    secure: false,
    changeOrigin: false,
    ws: true,
    configure: (proxy) => {
      proxy.on('proxyRes', (proxyRes, _request, response) => {
        if (proxyRes.headers['content-type']?.startsWith('text/event-stream')) {
          process.nextTick(() => {
            response.flushHeaders();
          });
        }
        proxyRes.on('close', () => {
          if (!response.writableEnded) {
            response.destroy();
          }
        });
      });
    },
  },
};
