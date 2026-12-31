// Do not intercept beforeinstallprompt: Chrome/Edge use their own native UI,
// iOS uses Safari's Share > Add to Home Screen. No custom promotion or prompts.
if('serviceWorker' in navigator&&window.isSecureContext){
    window.addEventListener('load',()=>navigator.serviceWorker.register('/sw.js',{scope:'/',updateViaCache:'none'}).catch(()=>{}),{once:true});
}
