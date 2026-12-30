ent-VisitorOrderMonitor = order monitor
    .desc = Visitors order food and drinks here. The orders show up on the monitors of the cook and the bartender.
ent-CookOrderMonitor = cook monitor
    .desc = Lists every dish the visitors of the station have ordered. Prints recipes.
ent-BartenderOrderMonitor = bartender monitor
    .desc = Lists every drink the visitors of the station have ordered. Prints recipes.

visitor-order-title-dishes = Cook monitor
visitor-order-title-drinks = Bartender monitor
visitor-order-none = No orders
visitor-order-count = Orders: { $count }
visitor-order-customer = Customer: { $name }
visitor-order-price = Pays: { $price } cr.
visitor-order-time = Waits { $time } more
visitor-order-print = Print recipe


visitor-order-recipe-name = recipe: { $item }
visitor-order-recipe-title = [head=2]{ $item }[/head]
visitor-order-recipe-ingredients = [bold]Ingredients[/bold]
visitor-order-recipe-solid = [bullet/]{ $name }: { $amount } pcs.
visitor-order-recipe-reagent = [bullet/]{ $name }: { $amount } u
visitor-order-recipe-catalyst = [bullet/]{ $name }: { $amount } u, not used up
visitor-order-recipe-cook = Put everything into a microwave and cook for { $time } seconds.
visitor-order-recipe-mix = Mix everything in one container.
visitor-order-recipe-step = Pour everything into one container. Method: { $step }.
visitor-order-recipe-min-temp = Mixture temperature: at least { $temp } K.
visitor-order-recipe-max-temp = Mixture temperature: at most { $temp } K.
visitor-order-recipe-output = Makes { $amount } u.
visitor-order-recipe-glass = Serve in a glass.
