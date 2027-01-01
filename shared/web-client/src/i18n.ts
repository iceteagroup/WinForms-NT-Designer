// The designer's user interface in English, Italian, Spanish, French and German. The English text is the key:
// t() translates it, and localizePage() translates the page as it is built (titles, labels, placeholders, the text of
// buttons, menus and headers), whether the markup or the code set them. The host passes its language (lang=); else
// the browser's. Words Visual Studio translates are translated as its localized versions do.

export type Language = "en" | "it" | "es" | "fr" | "de";

// [Italiano, Español, Français, Deutsch]
const table: Record<string, readonly [string, string, string, string]> = {
  // The designer's toolbar.
  "Theme": ["Tema", "Tema", "Thème", "Design"],
  "Theme of the designer": ["Tema della finestra di progettazione", "Tema del diseñador", "Thème du concepteur", "Design des Designers"],
  "Auto": ["Automatico", "Automático", "Automatique", "Automatisch"],
  "Light": ["Chiaro", "Claro", "Clair", "Hell"],
  "Dark": ["Scuro", "Oscuro", "Sombre", "Dunkel"],
  "Undo": ["Annulla", "Deshacer", "Annuler", "Rückgängig"],
  "Redo": ["Ripeti", "Rehacer", "Rétablir", "Wiederholen"],
  "{0} Tasks": ["Attività di {0}", "Tareas de {0}", "Tâches {0}", "{0}-Aufgaben"],
  "Undo (Ctrl+Z)": ["Annulla (CTRL+Z)", "Deshacer (Ctrl+Z)", "Annuler (Ctrl+Z)", "Rückgängig (STRG+Z)"],
  "Redo (Ctrl+Y)": ["Ripeti (CTRL+Y)", "Rehacer (Ctrl+Y)", "Rétablir (Ctrl+Y)", "Wiederholen (STRG+Y)"],
  "Toolbox": ["Casella degli strumenti", "Cuadro de herramientas", "Boîte à outils", "Toolbox"],
  "Properties": ["Proprietà", "Propiedades", "Propriétés", "Eigenschaften"],
  "Outline": ["Struttura", "Esquema", "Structure", "Gliederung"],
  "Document Outline": ["Struttura documento", "Esquema del documento", "Structure du document", "Dokumentgliederung"],
  "Document outline": ["Struttura documento", "Esquema del documento", "Structure du document", "Dokumentgliederung"],
  "Snap to Grid": ["Allinea alla griglia", "Ajustar a la cuadrícula", "Aligner sur la grille", "Am Raster ausrichten"],
  "Tab Order": ["Ordine di tabulazione", "Orden de tabulación", "Ordre de tabulation", "Aktivierreihenfolge"],
  "Visibility": ["Visibilità", "Visibilidad", "Visibilité", "Sichtbarkeit"],
  "Show the controls whose Visible is false": ["Mostra i controlli con Visible impostato su false", "Mostrar los controles cuyo Visible es false", "Afficher les contrôles dont Visible est false", "Steuerelemente anzeigen, deren Visible false ist"],
  "View Code": ["Visualizza codice", "Ver código", "Afficher le code", "Code anzeigen"],
  // The Format menu, as Visual Studio's localized versions word it.
  "Align": ["Allinea", "Alinear", "Aligner", "Ausrichten"],
  "Lefts": ["A sinistra", "Izquierda", "Bords gauches", "Links"],
  "Centers": ["Al centro", "Centros", "Centres", "Zentren"],
  "Rights": ["A destra", "Derecha", "Bords droits", "Rechts"],
  "Tops": ["In alto", "Superior", "Hauts", "Oben"],
  "Middles": ["Al centro verticalmente", "Medios", "Milieux", "Mitten"],
  "Bottoms": ["In basso", "Inferior", "Bas", "Unten"],
  "Width": ["Larghezza", "Ancho", "Largeur", "Breite"],
  "Height": ["Altezza", "Alto", "Hauteur", "Höhe"],
  "Both": ["Entrambe", "Ambos", "Les deux", "Beide"],
  "Size to Grid": ["Ridimensiona in base alla griglia", "Ajustar tamaño a la cuadrícula", "Ajuster la taille à la grille", "An Raster anpassen"],
  "Horizontal Spacing": ["Spaziatura orizzontale", "Espacio horizontal", "Espacement horizontal", "Horizontaler Abstand"],
  "Vertical Spacing": ["Spaziatura verticale", "Espacio vertical", "Espacement vertical", "Vertikaler Abstand"],
  "Make Equal": ["Rendi uguale", "Igualar", "Rendre égal", "Angleichen"],
  "Increase": ["Aumenta", "Aumentar", "Augmenter", "Vergrößern"],
  "Decrease": ["Riduci", "Disminuir", "Diminuer", "Verkleinern"],
  "Remove": ["Rimuovi", "Quitar", "Supprimer", "Entfernen"],
  "Center in Form": ["Centra nel form", "Centrar en el formulario", "Centrer dans le formulaire", "Im Formular zentrieren"],
  "Horizontally": ["Orizzontalmente", "Horizontalmente", "Horizontalement", "Horizontal"],
  "Vertically": ["Verticalmente", "Verticalmente", "Verticalement", "Vertikal"],
  // The inheritance glyph's tooltip, as Visual Studio's localized versions word it.
  "Inherited control": ["Controllo ereditato", "Control heredado", "Contrôle hérité", "Geerbtes Steuerelement"],
  "Hide on the design surface": ["Nascondi nell'area di progettazione", "Ocultar en la superficie de diseño", "Masquer sur l'aire de conception", "Auf der Entwurfsoberfläche ausblenden"],
  "Show on the design surface": ["Mostra nell'area di progettazione", "Mostrar en la superficie de diseño", "Afficher sur l'aire de conception", "Auf der Entwurfsoberfläche einblenden"],
  "Hidden with its parent": ["Nascosto con il contenitore", "Oculto con su contenedor", "Masqué avec son conteneur", "Mit dem Container ausgeblendet"],
  "Lock": ["Blocca", "Bloquear", "Verrouiller", "Sperren"],
  "Unlock": ["Sblocca", "Desbloquear", "Déverrouiller", "Entsperren"],
  "Inherited control (Private)": ["Controllo ereditato (privato)", "Control heredado (privado)", "Contrôle hérité (privé)", "Geerbtes Steuerelement (privat)"],
  "View Designer Code": ["Visualizza codice della finestra di progettazione", "Ver código del diseñador", "Afficher le code du concepteur", "Designercode anzeigen"],
  "Zoom": ["Zoom", "Zoom", "Zoom", "Zoom"],
  "Zoom in": ["Zoom avanti", "Acercar", "Zoom avant", "Vergrößern"],
  "Zoom out": ["Zoom indietro", "Alejar", "Zoom arrière", "Verkleinern"],
  "Zoom in (Ctrl+=)": ["Zoom avanti (CTRL+=)", "Acercar (Ctrl+=)", "Zoom avant (Ctrl+=)", "Vergrößern (STRG+=)"],
  "Zoom out (Ctrl+-)": ["Zoom indietro (CTRL+-)", "Alejar (Ctrl+-)", "Zoom arrière (Ctrl+-)", "Verkleinern (STRG+-)"],
  "Zoom slider": ["Dispositivo di scorrimento dello zoom", "Control deslizante de zoom", "Curseur de zoom", "Zoomregler"],
  "Form theme": ["Tema del form", "Tema del formulario", "Thème du formulaire", "Formulardesign"],
  "The theme the form is drawn with": ["Il tema con cui viene disegnato il form", "El tema con el que se dibuja el formulario", "Le thème avec lequel le formulaire est dessiné", "Das Design, mit dem das Formular gezeichnet wird"],
  "More": ["Altro", "Más", "Plus", "Mehr"],
  "Designer": ["Finestra di progettazione", "Diseñador", "Concepteur", "Designer"],
  "Design surface": ["Area di progettazione", "Superficie de diseño", "Surface de conception", "Entwurfsoberfläche"],
  "Component tray": ["Barra dei componenti", "Bandeja de componentes", "Barre d'état des composants", "Komponentenfach"],
  "Designer code": ["Codice della finestra di progettazione", "Código del diseñador", "Code du concepteur", "Designercode"],
  "Close": ["Chiudi", "Cerrar", "Fermer", "Schließen"],
  "Problems": ["Problemi", "Problemas", "Problèmes", "Probleme"],
  "Smart tag": ["Smart tag", "Etiqueta inteligente", "Balise active", "Smarttag"],
  "Property editor": ["Editor di proprietà", "Editor de propiedades", "Éditeur de propriété", "Eigenschaften-Editor"],
  "The form cannot be shown": ["Impossibile visualizzare il form", "No se puede mostrar el formulario", "Impossible d'afficher le formulaire", "Das Formular kann nicht angezeigt werden"],
  "Click: add a snap line. Click its marker: remove it. Drag the line or its marker: move it with the controls on it.": [
    "Clic: aggiunge una guida. Clic sul suo indicatore: la rimuove. Trascinare la guida o l'indicatore: la sposta con i controlli allineati.",
    "Clic: agrega una guía. Clic en su marcador: la quita. Arrastrar la guía o su marcador: la mueve con los controles sobre ella.",
    "Clic : ajoute un repère. Clic sur son marqueur : le supprime. Faire glisser le repère ou son marqueur : le déplace avec les contrôles qui s'y trouvent.",
    "Klicken: Hilfslinie hinzufügen. Klick auf ihre Markierung: entfernen. Linie oder Markierung ziehen: mit den Steuerelementen darauf verschieben.",
  ],

  // A document its host holds read-only.
  "Read-only": ["Sola lettura", "Solo lectura", "Lecture seule", "Schreibgeschützt"],
  "The document is read-only.": ["Il documento è di sola lettura.", "El documento es de solo lectura.", "Le document est en lecture seule.", "Das Dokument ist schreibgeschützt."],

  // A value the property grid's server refused.
  "Invalid property value: {0}": ["Valore della proprietà non valido: {0}", "Valor de propiedad no válido: {0}", "Valeur de propriété non valide : {0}", "Ungültiger Eigenschaftswert: {0}"],

  // The language a Localizable form is shown in.
  "Language: {0}": ["Lingua: {0}", "Idioma: {0}", "Langue : {0}", "Sprache: {0}"],
  "The form is shown in {0}: localizable values go to this language's resource file. Switch Language to (Default) to add, delete, rename or re-parent components.": [
    "Il form è visualizzato in {0}: i valori localizzabili vengono scritti nel file di risorse di questa lingua. Passare a (Default) in Language per aggiungere, eliminare, rinominare o spostare in un altro contenitore i componenti.",
    "El formulario se muestra en {0}: los valores localizables se escriben en el archivo de recursos de este idioma. Cambie Language a (Default) para agregar, eliminar, cambiar de nombre o de contenedor los componentes.",
    "Le formulaire est affiché en {0} : les valeurs localisables vont dans le fichier de ressources de cette langue. Passez Language à (Default) pour ajouter, supprimer, renommer ou changer de parent les composants.",
    "Das Formular wird in {0} angezeigt: Lokalisierbare Werte werden in die Ressourcendatei dieser Sprache geschrieben. Stellen Sie Language auf (Default), um Komponenten hinzuzufügen, zu löschen, umzubenennen oder umzuhängen.",
  ],
  "Click to choose another language.": ["Fare clic per scegliere un'altra lingua.", "Haga clic para elegir otro idioma.", "Cliquez pour choisir une autre langue.", "Klicken Sie, um eine andere Sprache zu wählen."],
  "Switch Language to (Default) to add components.": [
    "Passare a (Default) in Language per aggiungere componenti.",
    "Cambie Language a (Default) para agregar componentes.",
    "Passez Language à (Default) pour ajouter des composants.",
    "Stellen Sie Language auf (Default), um Komponenten hinzuzufügen.",
  ],

  // The toolbox.
  "Search toolbox": ["Cerca nella casella degli strumenti", "Buscar en el cuadro de herramientas", "Rechercher dans la boîte à outils", "Toolbox durchsuchen"],
  "Show icons only": ["Mostra solo icone", "Mostrar solo iconos", "Afficher uniquement les icônes", "Nur Symbole anzeigen"],
  "Refresh": ["Aggiorna", "Actualizar", "Actualiser", "Aktualisieren"],
  "Refresh (rebuild the project and reload its references)": [
    "Aggiorna (ricompila il progetto e ricarica i riferimenti)",
    "Actualizar (recompilar el proyecto y volver a cargar sus referencias)",
    "Actualiser (régénérer le projet et recharger ses références)",
    "Aktualisieren (Projekt neu erstellen und Verweise neu laden)",
  ],
  "All Windows Forms": ["Tutti i Windows Form", "Todos los formularios Windows Forms", "Tous les Windows Forms", "Alle Windows Forms"],
  "Common Controls": ["Controlli comuni", "Controles comunes", "Contrôles communs", "Allgemeine Steuerelemente"],
  "Containers": ["Contenitori", "Contenedores", "Conteneurs", "Container"],
  "Menus & Toolbars": ["Menu e barre degli strumenti", "Menús y barras de herramientas", "Menus et barres d'outils", "Menüs & Symbolleisten"],
  "Data": ["Dati", "Datos", "Données", "Daten"],
  "Components": ["Componenti", "Componentes", "Composants", "Komponenten"],
  "Printing": ["Stampa", "Impresión", "Impression", "Drucken"],
  "Dialogs": ["Finestre di dialogo", "Cuadros de diálogo", "Boîtes de dialogue", "Dialogfelder"],
  "General": ["Generale", "General", "Général", "Allgemein"],

  // The property grid.
  "Component": ["Componente", "Componente", "Composant", "Komponente"],
  "Categorized": ["Per categoria", "Por categorías", "Par catégorie", "Nach Kategorie"],
  "Alphabetical": ["Alfabetico", "Alfabético", "Alphabétique", "Alphabetisch"],
  "Events": ["Eventi", "Eventos", "Événements", "Ereignisse"],
  "Description": ["Descrizione", "Descripción", "Description", "Beschreibung"],
  "Reset": ["Reimposta", "Restablecer", "Réinitialiser", "Zurücksetzen"],
  "Resize the name column": ["Ridimensiona la colonna dei nomi", "Cambiar el tamaño de la columna de nombres", "Redimensionner la colonne des noms", "Größe der Namensspalte ändern"],
  "Changed from its default value: double-click to reset it": [
    "Modificato rispetto al valore predefinito: fare doppio clic per reimpostarlo",
    "Cambiado respecto a su valor predeterminado: haga doble clic para restablecerlo",
    "Modifié par rapport à sa valeur par défaut : double-cliquez pour le réinitialiser",
    "Vom Standardwert geändert: zum Zurücksetzen doppelklicken",
  ],
  "Localizable: in a Localizable form the value is kept in the form's .resx": [
    "Localizzabile: in un form localizzabile il valore è salvato nel file .resx del form",
    "Localizable: en un formulario localizable el valor se guarda en el .resx del formulario",
    "Localisable : dans un formulaire localisable, la valeur est conservée dans le .resx du formulaire",
    "Lokalisierbar: In einem lokalisierbaren Formular wird der Wert in der RESX-Datei des Formulars gespeichert",
  ],
  "Misc": ["Varie", "Varios", "Divers", "Sonstiges"],
  "Accessibility": ["Accessibilità", "Accesibilidad", "Accessibilité", "Barrierefreiheit"],
  "Appearance": ["Aspetto", "Apariencia", "Apparence", "Darstellung"],
  "Behavior": ["Comportamento", "Comportamiento", "Comportement", "Verhalten"],
  "Design": ["Progettazione", "Diseño", "Design", "Entwurf"],
  "Focus": ["Stato attivo", "Foco", "Focus", "Fokus"],
  "Layout": ["Layout", "Diseño", "Disposition", "Layout"],
  "Window Style": ["Stile finestra", "Estilo de ventana", "Style de fenêtre", "Fensterstil"],
  "Action": ["Azione", "Acción", "Action", "Aktion"],
  "Drag Drop": ["Trascinamento della selezione", "Arrastrar y colocar", "Glisser-déplacer", "Drag & Drop"],
  "Key": ["Tasto", "Tecla", "Touche", "Taste"],
  "Mouse": ["Mouse", "Mouse", "Souris", "Maus"],
  "Property Changed": ["Proprietà modificata", "Propiedad cambiada", "Propriété modifiée", "Eigenschaft geändert"],

  // The outline.
  "Expand All": ["Espandi tutto", "Expandir todo", "Développer tout", "Alle erweitern"],
  "Collapse All": ["Comprimi tutto", "Contraer todo", "Réduire tout", "Alle reduzieren"],
  "Move Up": ["Sposta su", "Subir", "Monter", "Nach oben"],
  "Move Down": ["Sposta giù", "Bajar", "Descendre", "Nach unten"],
  "Promote": ["Alza di livello", "Promover", "Promouvoir", "Höherstufen"],
  "Demote": ["Abbassa di livello", "Degradar", "Abaisser", "Tieferstufen"],

  // The problems bar.
  "Try again": ["Riprova", "Reintentar", "Réessayer", "Erneut versuchen"],
  // The progress of a build.
  "Preparing the build… {0} s": ["Preparazione della compilazione… {0} s", "Preparando la compilación… {0} s", "Préparation de la génération… {0} s", "Build wird vorbereitet… {0} s"],
  "Building the project… {0} s": ["Compilazione del progetto… {0} s", "Compilando el proyecto… {0} s", "Génération du projet… {0} s", "Projekt wird erstellt… {0} s"],
  "Building the project… {0} s ({1} is built)": ["Compilazione del progetto… {0} s ({1} compilato)", "Compilando el proyecto… {0} s ({1} compilado)", "Génération du projet… {0} s ({1} généré)", "Projekt wird erstellt… {0} s ({1} erstellt)"],
  "Loading the build… {0} s": ["Caricamento della compilazione… {0} s", "Cargando la compilación… {0} s", "Chargement de la génération… {0} s", "Build wird geladen… {0} s"],
  "Cancel": ["Annulla", "Cancelar", "Annuler", "Abbrechen"],
  "Cancel the build": ["Annulla la compilazione", "Cancelar la compilación", "Annuler la génération", "Build abbrechen"],
  "The build was cancelled": ["La compilazione è stata annullata", "La compilación se canceló", "La génération a été annulée", "Der Build wurde abgebrochen"],
  // No status line: the notices and the lost connection.
  "Reload": ["Ricarica", "Recargar", "Recharger", "Neu laden"],
  "Toolbox refreshed": ["Casella degli strumenti aggiornata", "Cuadro de herramientas actualizado", "Boîte à outils actualisée", "Toolbox aktualisiert"],
  "The build failed: the toolbox shows the last build's items": ["La compilazione non è riuscita: la casella degli strumenti mostra gli elementi dell'ultima compilazione", "La compilación falló: el cuadro de herramientas muestra los elementos de la última compilación", "La génération a échoué : la boîte à outils affiche les éléments de la dernière génération", "Der Build ist fehlgeschlagen: Die Toolbox zeigt die Elemente des letzten Builds"],
  "The designer could not connect to its server": ["La finestra di progettazione non è riuscita a connettersi al server", "El diseñador no pudo conectarse a su servidor", "Le concepteur n'a pas pu se connecter à son serveur", "Der Designer konnte keine Verbindung zu seinem Server herstellen"],
  "The connection to the designer server was lost": ["La connessione al server della finestra di progettazione è stata persa", "Se perdió la conexión con el servidor del diseñador", "La connexion au serveur du concepteur a été perdue", "Die Verbindung zum Designerserver wurde getrennt"],
  "Restart the designer": ["Riavvia la finestra di progettazione", "Reiniciar el diseñador", "Redémarrer le concepteur", "Designer neu starten"],
  "The form's unsaved changes are kept in the editor.": ["Le modifiche non salvate del form restano nell'editor.", "Los cambios sin guardar del formulario se conservan en el editor.", "Les modifications non enregistrées du formulaire sont conservées dans l'éditeur.", "Die nicht gespeicherten Änderungen des Formulars bleiben im Editor erhalten."],
  "Reload the designer this window belongs to: the window follows it.": ["Ricaricare la finestra di progettazione a cui appartiene questa finestra: la finestra la segue.", "Recargue el diseñador al que pertenece esta ventana: la ventana lo sigue.", "Rechargez le concepteur auquel appartient cette fenêtre : la fenêtre le suit.", "Laden Sie den Designer neu, zu dem dieses Fenster gehört: Das Fenster folgt ihm."],
  "The designer server does not answer. Start it again, then reload.": ["Il server della finestra di progettazione non risponde. Riavviarlo, quindi ricaricare.", "El servidor del diseñador no responde. Inícielo de nuevo y recargue.", "Le serveur du concepteur ne répond pas. Redémarrez-le, puis rechargez.", "Der Designerserver antwortet nicht. Starten Sie ihn neu und laden Sie dann neu."],
  "Reload connects again. If the designer server stopped, start it again first.": ["Ricarica per riconnettersi. Se il server della finestra di progettazione si è arrestato, riavviarlo prima.", "Recargar vuelve a conectar. Si el servidor del diseñador se detuvo, inícielo de nuevo antes.", "Recharger rétablit la connexion. Si le serveur du concepteur s'est arrêté, redémarrez-le d'abord.", "Neu laden stellt die Verbindung wieder her. Wenn der Designerserver beendet wurde, zuerst neu starten."],
  "Rebuild project and try again": ["Ricompila il progetto e riprova", "Recompilar el proyecto y reintentar", "Régénérer le projet et réessayer", "Projekt neu erstellen und erneut versuchen"],
  "Building…": ["Compilazione…", "Compilando…", "Génération…", "Erstellen…"],
  "Show the form anyway": ["Mostra comunque il form", "Mostrar el formulario de todos modos", "Afficher quand même le formulaire", "Formular trotzdem anzeigen"],
  "Dismiss": ["Ignora", "Descartar", "Ignorer", "Schließen"],

  // Commands (the server's labels) and the surface's context menu.
  "Cut": ["Taglia", "Cortar", "Couper", "Ausschneiden"],
  "Copy": ["Copia", "Copiar", "Copier", "Kopieren"],
  "Paste": ["Incolla", "Pegar", "Coller", "Einfügen"],
  "Delete": ["Elimina", "Eliminar", "Supprimer", "Löschen"],
  "Select All": ["Seleziona tutto", "Seleccionar todo", "Sélectionner tout", "Alle auswählen"],
  "Bring to Front": ["Porta in primo piano", "Traer al frente", "Mettre au premier plan", "In den Vordergrund"],
  "Send to Back": ["Porta in secondo piano", "Enviar al fondo", "Mettre à l'arrière-plan", "In den Hintergrund"],
  "Align to Grid": ["Allinea alla griglia", "Alinear a la cuadrícula", "Aligner sur la grille", "Am Raster ausrichten"],
  "Lock Controls": ["Blocca controlli", "Bloquear controles", "Verrouiller les contrôles", "Steuerelemente sperren"],
  "Search": ["Cerca", "Buscar", "Rechercher", "Suchen"],
  "Commands": ["Comandi", "Comandos", "Commandes", "Befehle"],
  "Rewrite in Modern C#": ["Riscrivi in C# moderno", "Reescribir en C# moderno", "Réécrire en C# moderne", "In modernem C# neu schreiben"],
  "Keep this. and Namespaces": ["Mantieni this. e gli spazi dei nomi", "Mantener this. y los espacios de nombres", "Garder this. et les espaces de noms", "this. und Namespaces beibehalten"],
  "Without this. and Namespaces": ["Senza this. e spazi dei nomi", "Sin this. ni espacios de nombres", "Sans this. ni espaces de noms", "Ohne this. und Namespaces"],
  "Convert to XAML": ["Converti in XAML", "Convertir a XAML", "Convertir en XAML", "In XAML konvertieren"],
  "Convert to Code": ["Converti in codice", "Convertir a código", "Convertir en code", "In Code konvertieren"],
  "Default Event Handler": ["Gestore eventi predefinito", "Controlador de eventos predeterminado", "Gestionnaire d'événements par défaut", "Standardereignishandler"],
  "Select '{0}'": ["Seleziona '{0}'", "Seleccionar '{0}'", "Sélectionner '{0}'", "'{0}' auswählen"],
  "Align Lefts": ["Allinea a sinistra", "Alinear a la izquierda", "Aligner les bords gauches", "Links ausrichten"],
  "Align Centers": ["Allinea al centro", "Alinear al centro", "Aligner les centres", "Zentriert ausrichten"],
  "Align Rights": ["Allinea a destra", "Alinear a la derecha", "Aligner les bords droits", "Rechts ausrichten"],
  "Align Tops": ["Allinea in alto", "Alinear arriba", "Aligner les bords supérieurs", "Oben ausrichten"],
  "Align Middles": ["Allinea al centro verticalmente", "Alinear al medio", "Aligner les milieux", "Mittig ausrichten"],
  "Align Bottoms": ["Allinea in basso", "Alinear abajo", "Aligner les bords inférieurs", "Unten ausrichten"],
  "Make Same Width": ["Rendi uguale la larghezza", "Igualar ancho", "Uniformiser la largeur", "Gleiche Breite"],
  "Make Same Height": ["Rendi uguale l'altezza", "Igualar alto", "Uniformiser la hauteur", "Gleiche Höhe"],
  "Make Same Size": ["Rendi uguale la dimensione", "Igualar tamaño", "Uniformiser la taille", "Gleiche Größe"],
  "Center Horizontally": ["Centra orizzontalmente", "Centrar horizontalmente", "Centrer horizontalement", "Horizontal zentrieren"],
  "Center Vertically": ["Centra verticalmente", "Centrar verticalmente", "Centrer verticalement", "Vertikal zentrieren"],

  // The error page, worded as Visual Studio's localized versions word theirs.
  "To prevent possible data loss before loading the designer, the following errors must be resolved:": [
    "Per evitare la possibile perdita di dati prima del caricamento della finestra di progettazione, è necessario risolvere gli errori seguenti:",
    "Para evitar una posible pérdida de datos antes de cargar el diseñador, se deben resolver los siguientes errores:",
    "Pour éviter une éventuelle perte de données avant le chargement du concepteur, les erreurs suivantes doivent être résolues :",
    "Um einen möglichen Datenverlust vor dem Laden des Designers zu verhindern, müssen die folgenden Fehler behoben werden:",
  ],
  "{0} cannot be shown in the designer": ["Impossibile visualizzare {0} nella finestra di progettazione", "{0} no se puede mostrar en el diseñador", "Impossible d'afficher {0} dans le concepteur", "{0} kann im Designer nicht angezeigt werden"],
  "Continue without fixing the errors": ["Continua senza correggere gli errori", "Continuar sin corregir los errores", "Continuer sans corriger les erreurs", "Ohne Beheben der Fehler fortfahren"],
  "The C# compiler reports this error: the project does not build. Fix the code at the place above and save; the designer builds the project again and reloads the form.": [
    "Il compilatore C# segnala questo errore: il progetto non viene compilato. Correggere il codice nel punto indicato sopra e salvare; la finestra di progettazione ricompila il progetto e ricarica il form.",
    "El compilador de C# notifica este error: el proyecto no se compila. Corrija el código en el lugar indicado arriba y guarde; el diseñador vuelve a compilar el proyecto y recarga el formulario.",
    "Le compilateur C# signale cette erreur : le projet ne se génère pas. Corrigez le code à l'endroit indiqué ci-dessus et enregistrez ; le concepteur régénère le projet et recharge le formulaire.",
    "Der C#-Compiler meldet diesen Fehler: Das Projekt lässt sich nicht erstellen. Korrigieren Sie den Code an der oben genannten Stelle und speichern Sie; der Designer erstellt das Projekt erneut und lädt das Formular neu.",
  ],
  "InitializeComponent does not parse as C#. The designer cannot tell which statements around the error belong to the form, so it may show the form without them, and write the form again without them when it saves.": [
    "InitializeComponent non è C# valido. La finestra di progettazione non può stabilire quali istruzioni intorno all'errore appartengono al form: potrebbe mostrare il form senza di esse e riscriverlo senza di esse al salvataggio.",
    "InitializeComponent no es C# válido. El diseñador no puede saber qué instrucciones alrededor del error pertenecen al formulario, por lo que puede mostrarlo sin ellas y volver a escribirlo sin ellas al guardar.",
    "InitializeComponent n'est pas du C# valide. Le concepteur ne peut pas savoir quelles instructions autour de l'erreur appartiennent au formulaire : il peut l'afficher sans elles et le réécrire sans elles à l'enregistrement.",
    "InitializeComponent ist kein gültiges C#. Der Designer kann nicht erkennen, welche Anweisungen um den Fehler zum Formular gehören; er zeigt das Formular möglicherweise ohne sie an und schreibt es beim Speichern ohne sie neu.",
  ],
  "The designer could not create the form from InitializeComponent: a statement in it failed, or a control's own code threw while the designer created it. The place above is the code that failed.": [
    "La finestra di progettazione non è riuscita a creare il form da InitializeComponent: un'istruzione non è riuscita, oppure il codice di un controllo ha generato un'eccezione durante la creazione. Il punto indicato sopra è il codice che non è riuscito.",
    "El diseñador no pudo crear el formulario a partir de InitializeComponent: una instrucción falló, o el código de un control produjo una excepción al crearlo. El lugar indicado arriba es el código que falló.",
    "Le concepteur n'a pas pu créer le formulaire à partir d'InitializeComponent : une instruction a échoué, ou le code d'un contrôle a levé une exception pendant sa création. L'endroit indiqué ci-dessus est le code qui a échoué.",
    "Der Designer konnte das Formular nicht aus InitializeComponent erstellen: Eine Anweisung ist fehlgeschlagen, oder der Code eines Steuerelements hat beim Erstellen eine Ausnahme ausgelöst. Die oben genannte Stelle ist der fehlgeschlagene Code.",
  ],
  "The project did not build, or its output could not be loaded: the designer needs the project's build for its own controls and types. Fix the build errors, then rebuild the project.": [
    "Il progetto non è stato compilato oppure il suo output non può essere caricato: la finestra di progettazione ne ha bisogno per i controlli e i tipi del progetto. Correggere gli errori di compilazione, quindi ricompilare il progetto.",
    "El proyecto no se compiló o su resultado no se pudo cargar: el diseñador lo necesita para los controles y tipos del proyecto. Corrija los errores de compilación y vuelva a compilar el proyecto.",
    "Le projet ne s'est pas généré ou sa sortie n'a pas pu être chargée : le concepteur en a besoin pour les contrôles et types du projet. Corrigez les erreurs de génération, puis régénérez le projet.",
    "Das Projekt wurde nicht erstellt, oder seine Ausgabe konnte nicht geladen werden: Der Designer benötigt sie für die Steuerelemente und Typen des Projekts. Beheben Sie die Buildfehler, und erstellen Sie das Projekt neu.",
  ],
  "The form's type is no longer in the project's build, or creating it failed after a rebuild. The designer keeps the form as it was last loaded.": [
    "Il tipo del form non è più nella build del progetto, oppure la sua creazione non è riuscita dopo una ricompilazione. La finestra di progettazione mantiene il form come era all'ultimo caricamento.",
    "El tipo del formulario ya no está en la compilación del proyecto, o su creación falló tras volver a compilar. El diseñador conserva el formulario tal como se cargó por última vez.",
    "Le type du formulaire n'est plus dans la génération du projet, ou sa création a échoué après une régénération. Le concepteur conserve le formulaire tel qu'il a été chargé la dernière fois.",
    "Der Typ des Formulars ist nicht mehr im Build des Projekts, oder seine Erstellung ist nach einem Neuerstellen fehlgeschlagen. Der Designer behält das Formular so, wie es zuletzt geladen wurde.",
  ],
  "The designer could not open the document. If the message above names a file that does not exist or cannot be read, check the path; otherwise the designer's output log may say more.": [
    "La finestra di progettazione non è riuscita ad aprire il documento. Se il messaggio sopra indica un file inesistente o non leggibile, controllare il percorso; altrimenti il log di output della finestra di progettazione può fornire altri dettagli.",
    "El diseñador no pudo abrir el documento. Si el mensaje anterior nombra un archivo que no existe o no se puede leer, compruebe la ruta; si no, el registro de salida del diseñador puede dar más detalles.",
    "Le concepteur n'a pas pu ouvrir le document. Si le message ci-dessus nomme un fichier inexistant ou illisible, vérifiez le chemin ; sinon, le journal de sortie du concepteur peut en dire plus.",
    "Der Designer konnte das Dokument nicht öffnen. Wenn die obige Meldung eine Datei nennt, die nicht existiert oder nicht gelesen werden kann, prüfen Sie den Pfad; andernfalls enthält das Ausgabeprotokoll des Designers möglicherweise weitere Informationen.",
  ],
  "The designer reads InitializeComponent as written and never runs the form's own code. Fix the code at the place above, save, then try again.": [
    "La finestra di progettazione legge InitializeComponent così com'è scritto e non esegue mai il codice del form. Correggere il codice nel punto indicato sopra, salvare e riprovare.",
    "El diseñador lee InitializeComponent tal como está escrito y nunca ejecuta el código del propio formulario. Corrija el código en el lugar indicado arriba, guarde y vuelva a intentarlo.",
    "Le concepteur lit InitializeComponent tel qu'il est écrit et n'exécute jamais le code du formulaire. Corrigez le code à l'endroit indiqué ci-dessus, enregistrez, puis réessayez.",
    "Der Designer liest InitializeComponent so, wie es geschrieben ist, und führt den eigenen Code des Formulars nie aus. Korrigieren Sie den Code an der oben genannten Stelle, speichern Sie, und versuchen Sie es erneut.",
  ],
  "The designer shows a form by reading its InitializeComponent method; it does not run the form's own code. When it cannot read all of it, the form it would show is not the form you wrote, and saving from that form could remove the code it did not read. This page keeps the designer closed until the errors are fixed, unless you choose to go on.": [
    "La finestra di progettazione mostra un form leggendo il suo metodo InitializeComponent; non esegue il codice del form. Quando non riesce a leggerlo tutto, il form che mostrerebbe non è quello che hai scritto, e salvarlo potrebbe rimuovere il codice non letto. Questa pagina tiene chiusa la finestra di progettazione finché gli errori non sono corretti, a meno che tu non scelga di continuare.",
    "El diseñador muestra un formulario leyendo su método InitializeComponent; no ejecuta el código del formulario. Cuando no puede leerlo entero, el formulario que mostraría no es el que escribió, y guardar desde ese formulario podría quitar el código que no leyó. Esta página mantiene cerrado el diseñador hasta que se corrijan los errores, a menos que decida continuar.",
    "Le concepteur affiche un formulaire en lisant sa méthode InitializeComponent ; il n'exécute pas le code du formulaire. Quand il ne peut pas tout lire, le formulaire qu'il afficherait n'est pas celui que vous avez écrit, et enregistrer depuis ce formulaire pourrait supprimer le code qu'il n'a pas lu. Cette page garde le concepteur fermé jusqu'à ce que les erreurs soient corrigées, sauf si vous choisissez de continuer.",
    "Der Designer zeigt ein Formular an, indem er dessen Methode InitializeComponent liest; den eigenen Code des Formulars führt er nicht aus. Kann er nicht alles lesen, ist das angezeigte Formular nicht das, das Sie geschrieben haben, und Speichern aus diesem Formular könnte den nicht gelesenen Code entfernen. Diese Seite hält den Designer geschlossen, bis die Fehler behoben sind, es sei denn, Sie entscheiden sich fortzufahren.",
  ],
  "The designer opens the form as far as it can read it. Ignoring the errors may result in the loss of data: when the designer saves the form, the code it could not read can be rewritten or removed.": [
    "La finestra di progettazione apre il form per quanto riesce a leggerlo. Ignorare gli errori può causare la perdita di dati: quando la finestra di progettazione salva il form, il codice che non è riuscita a leggere può essere riscritto o rimosso.",
    "El diseñador abre el formulario hasta donde puede leerlo. Omitir los errores puede provocar la pérdida de datos: al guardar el formulario, el código que el diseñador no pudo leer puede reescribirse o eliminarse.",
    "Le concepteur ouvre le formulaire dans la mesure où il peut le lire. Ignorer les erreurs peut entraîner une perte de données : lorsque le concepteur enregistre le formulaire, le code qu'il n'a pas pu lire peut être réécrit ou supprimé.",
    "Der Designer öffnet das Formular, soweit er es lesen kann. Das Ignorieren der Fehler kann zu Datenverlust führen: Beim Speichern des Formulars kann Code, den der Designer nicht lesen konnte, umgeschrieben oder entfernt werden.",
  ],
  "There are errors in the form's code: the designer cannot show the form as written.": [
    "Il codice del form contiene errori: la finestra di progettazione non può mostrare il form così com'è scritto.",
    "Hay errores en el código del formulario: el diseñador no puede mostrar el formulario tal como está escrito.",
    "Le code du formulaire contient des erreurs : le concepteur ne peut pas afficher le formulaire tel qu'il est écrit.",
    "Der Code des Formulars enthält Fehler: Der Designer kann das Formular nicht so anzeigen, wie es geschrieben ist.",
  ],
  "Ignore and Continue": ["Ignora e continua", "Omitir y continuar", "Ignorer et continuer", "Ignorieren und fortfahren"],
  "Why am I seeing this page?": ["Perché viene visualizzata questa pagina?", "¿Por qué veo esta página?", "Pourquoi cette page s'affiche-t-elle ?", "Warum wird diese Seite angezeigt?"],
  "Instances of this error ({0})": ["Istanze di questo errore ({0})", "Instancias de este error ({0})", "Instances de cette erreur ({0})", "Instanzen dieses Fehlers ({0})"],
  "Help with this error": ["Guida per questo errore", "Ayuda con este error", "Aide sur cette erreur", "Hilfe zu diesem Fehler"],
  "line {0}, column {1}": ["riga {0}, colonna {1}", "línea {0}, columna {1}", "ligne {0}, colonne {1}", "Zeile {0}, Spalte {1}"],
  "line {0}": ["riga {0}", "línea {0}", "ligne {0}", "Zeile {0}"],
  "1 error": ["1 errore", "1 error", "1 erreur", "1 Fehler"],
  "{0} errors": ["{0} errori", "{0} errores", "{0} erreurs", "{0} Fehler"],
  "Warnings and messages ({0})": ["Avvisi e messaggi ({0})", "Advertencias y mensajes ({0})", "Avertissements et messages ({0})", "Warnungen und Meldungen ({0})"],
  "Copy details": ["Copia dettagli", "Copiar detalles", "Copier les détails", "Details kopieren"],
  "Copied": ["Copiato", "Copiado", "Copié", "Kopiert"],
  // A collection's value in the property grid and the smart tag: its number of items.
  "(1 Item)": ["(1 elemento)", "(1 elemento)", "(1 élément)", "(1 Element)"],
  "({0} Items)": ["({0} elementi)", "({0} elementos)", "({0} éléments)", "({0} Elemente)"],
};

const languages: readonly Language[] = ["en", "it", "es", "fr", "de"];
let language: Language = "en";

/** The language of a tag ("it-IT", "de", ...): one of the designer's, else English. */
export function languageOf(tag: string | null | undefined): Language {
  const code = (tag ?? "").toLowerCase().split(/[-_]/)[0] as Language;
  return languages.includes(code) ? code : "en";
}

export function setLanguage(next: Language): void {
  language = next;
  if (typeof document !== "undefined") {
    document.documentElement.lang = next;
  }
}

export function currentLanguage(): Language {
  return language;
}

/** Whether the designer runs on macOS, where shortcuts are written with the Mac's key symbols. */
export const onMac: boolean = typeof navigator !== "undefined"
  && /mac/i.test((navigator as Navigator & { userAgentData?: { platform?: string } }).userAgentData?.platform ?? navigator.platform ?? "");

/**
 * A text's shortcuts as the system writes them: on macOS Ctrl (CTRL, STRG) is the Command key, as the
 * designer's keys take it (matchesShortcut), Shift and Alt are their symbols (Ctrl+Shift+Z: ⌘⇧Z); elsewhere unchanged.
 */
export function keyLabel(text: string, mac: boolean = onMac): string {
  return mac ? text.replace(/\b(?:Ctrl|CTRL|STRG)\+/g, "\u2318").replace(/\b(?:Shift|UMSCHALT)\+/g, "\u21e7").replace(/\bAlt\+/g, "\u2325") : text;
}

/** The text in the designer's language; {0}, {1}... are replaced by the arguments. */
export function t(text: string, ...args: readonly string[]): string {
  const row = table[text];
  const translated = language === "en" || !row ? text : row[languages.indexOf(language) - 1]!;
  return keyLabel(args.reduce((s, arg, i) => s.replaceAll(`{${i}}`, arg), translated));
}

/** A property's value as the grid shows it: a collection's number of items ("(3 Items)", from the server) translated. */
export function valueLabel(text: string): string {
  const count = /^\((\d+) Items\)$/.exec(text);
  return count ? t("({0} Items)", count[1]!) : text === "(1 Item)" ? t(text) : text;
}

/** The translation of a whole text when there is one (attributes and texts of the page); else the text itself. */
function translated(text: string): string {
  const trimmed = text.trim();
  return keyLabel(trimmed.length > 0 && table[trimmed] ? text.replace(trimmed, t(trimmed)) : text);
}

// Not the property grid's values: an enum value is not translated (only the toolbar's options are).
const textElements = "button, .label, .menu-item, .properties-category, .outline-tray, section[data-category] > h2, section[data-category] > h3, h1, legend, summary, #toolbar option";

function localizeElement(element: Element): void {
  for (const name of ["title", "aria-label", "placeholder"]) {
    const value = element.getAttribute(name);
    if (value) {
      const next = translated(value);
      if (next !== value) {
        element.setAttribute(name, next);
      }
    }
  }

  if (element.matches(textElements)) {
    for (const node of Array.from(element.childNodes)) {
      if (node.nodeType === Node.TEXT_NODE && node.textContent) {
        const next = translated(node.textContent);
        if (next !== node.textContent) {
          node.textContent = next;
        }
      }
    }
  }
}

/** Translates the page now and whatever is added or changed later (when the language is not English). */
export function localizePage(root: HTMLElement = document.body): void {
  // In English only the Mac's shortcuts change.
  if (language === "en" && !onMac) {
    return;
  }

  const all = (element: Element) => {
    localizeElement(element);
    element.querySelectorAll("*").forEach(localizeElement);
  };
  all(root);
  new MutationObserver((records) => {
    for (const record of records) {
      if (record.type === "attributes" && record.target instanceof Element) {
        localizeElement(record.target);
      } else if (record.type === "characterData" && record.target.parentElement) {
        localizeElement(record.target.parentElement);
      } else {
        record.addedNodes.forEach((node) => {
          if (node instanceof Element) {
            all(node);
          } else if (node.parentElement) {
            localizeElement(node.parentElement);
          }
        });
      }
    }
  }).observe(root, { subtree: true, childList: true, attributes: true, attributeFilter: ["title", "aria-label", "placeholder"], characterData: true });
}
