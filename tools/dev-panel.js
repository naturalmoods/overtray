// Buttons on the fake server's /dev page: each posts to the /dev endpoint in its data-post.
const log = document.getElementById('log');
for (const button of document.querySelectorAll('[data-post]')) {
  button.addEventListener('click', async () => {
    try {
      const response = await fetch(button.dataset.post, { method: 'POST' });
      log.textContent = `${button.textContent}: ${response.status}`;
    } catch (error) {
      log.textContent = `${button.textContent}: ${error.message}`;
    }
  });
}
