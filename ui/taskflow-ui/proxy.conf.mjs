const target = process.env['TASKFLOW_API_URL'] || 'http://localhost:8080';

export default {
  '/api': {
    target,
    secure: false,
    changeOrigin: false,
    configure: (proxy) => {
      proxy.on('proxyRes', (proxyRes, _request, response) => {
        proxyRes.on('close', () => {
          if (!response.writableEnded) {
            response.destroy();
          }
        });
      });
    },
  },
};
