window.submitGoogleCredential = function (response) {
    const form = document.getElementById("google-sign-in");
    form.elements.namedItem("credential").value = response.credential;
    form.requestSubmit();
};
