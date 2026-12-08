document.querySelector('#preview-tools').addEventListener('submit', (event) => {
    event.preventDefault();
    const [width, height] = document.querySelector('#device').value.split(',').map(Number);
    const path = document.querySelector('#page').value;
    document.querySelector('#frame').style.width = `${width}px`;
    document.querySelector('#portal-preview').style.height = `${height}px`;
    document.querySelector('#portal-preview').src = path;
    document.querySelector('#full-page').href = path;
});
